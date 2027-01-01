using System.Globalization;
using StatsDirect.Formulas;
using Cplx = System.Numerics.Complex;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// The worksheet functions against R (reference.R), a closed form, or a value worked out by hand. Each test names
/// the functions it covers; only those may be on the engine's checked list.
/// </summary>
static class FunctionTests
{
    static double R(string key) => Reference.Get(key);

    public static void All()
    {
        T.Run("statistics against R", Statistics);
        T.Run("numeric UNIQUE preserves selected rows and their eligibility", NumericUnique);
        T.Run("discarded projection preserves the comparison tolerance", OverflowLook);
        T.Run("exact members and uncertain neighbours keep their rows", ExactMembers);
        T.Run("exact searches keep the full uncertainty of distant keys", CloseMembers);
        T.Run("repeated MATCH checks keep the original first row and its uncertainty", RepeatedMembers);
        T.Run("saved rank and match positions need review when they move", SavedPositions);
        T.Run("isolated cuts preserve the membership of both tests", IsolatedCuts);
        T.Run("distinct cutoffs need the same rows on every check", DistinctSelections);
        T.Run("conditional sums reuse the same rows only while their inputs agree", ConditionalColumns);
        T.Run("a disputed filter blocks the result and its readers until corrected", DisputedFilter);
        T.Run("saved filter totals, discrepancies and restored weights", SavedFilterTotals);
        T.Run("filtered comparisons and changes to zero and negative weights", FilteredComparisons);
        T.Run("tied computed criteria can lose every copy of an extreme", TiedCriteria);
        T.Run("growing columns preserve each scan in worksheet order", GrowingColumn);
        T.Run("statistics on a longer column (kept answers)", LongerColumn);
        T.Run("a column of 100,000 numbers: the total, the mean and the spreads to the last digit", HundredThousand);
        T.Run("numbers that are all the same have no spread at all", NoSpread);
        T.Run("Excel's arithmetic at the edge of rounding", EdgeOfRounding);
        T.Run("regression and paired sums against R", Regression);
        T.Run("counting and summing by a test", Criteria);
        T.Run("probability functions against R", Distributions);
        T.Run("more probability functions against R", MoreDistributions);
        T.Run("tests of significance against R", Significance);
        T.Run("values counted with text and logical values", CountingAll);
        T.Run("frequencies, modes, ranks, counting", MoreStatistics);
        T.Run("matrices against R, and against inverses known exactly", Matrices);
        T.Run("lines by least squares against R", Lines);
        T.Run("mathematics", Mathematics);
        T.Run("rounding", Rounding);
        T.Run("logic and information", Logic);
        T.Run("lookups", Lookups);
        T.Run("lookups in a long column (kept index)", LongLookups);
        T.Run("arrays", Arrays);
        T.Run("text", TextFunctions);
        T.Run("texts too long to look for or to read a number from", LongTexts);
        T.Run("characters held as pairs, such as an emoji", Pairs);
        T.Run("dates", Dates);
        T.Run("days between dates, months on, and the time of the day", Moments);
        T.Run("more mathematics: hyperbolic functions against R, steps, bits and numerals", MoreMathematics);
        T.Run("weeks, years of 360 days and working days", MoreDates);
        T.Run("text taken apart, and values as text", MoreText);
        T.Run("the shapes of arrays, sorting by another array, places and addresses", Shapes);
        T.Run("the financial functions: Excel's documented examples, and what must hold between them", Financial);
        T.Run("AMORDEGRC between periods zero and one is for viewing only", FirstDepreciation);
        T.Run("the engineering functions: other bases, complex numbers beside .NET's own, units by their definitions", Engineering);
        T.Run("the database functions: Excel's documented orchard, and the rules for fields and criteria by hand", Database);
        T.Run("numbers written out as text and read back, and Excel's functions left alone on purpose", NumbersAsText);
        T.Run("SUBTOTAL and AGGREGATE: Excel's documented examples, totals inside totals, hidden rows as the engine is told them", Subtotals);
        T.Run("CELL and FORMULATEXT: what the engine knows of a cell, and what it is not told", CellFacts);
        T.Run("functions that are not on the checked list", Unchecked);
    }

    /// <summary>x in A, y in B, the group in C and the small whole numbers in D, as many times over as asked.</summary>
    static Book Data(int times = 1)
    {
        var b = new Book();
        int n = Reference.X.Count;
        for (int t = 0; t < times; t++)
            for (int i = 0; i < n; i++)
            {
                int row = t * n + i;
                b.S.SetNumber(row, 0, Reference.X[i]);
                b.S.SetNumber(row, 1, Reference.Y[i]);
                b.S.SetText(row, 2, Reference.G[i]);
                b.S.SetNumber(row, 3, Reference.K[i]);
            }
        return b;
    }

    // The two calculated deviations describe a mathematical tie. Whether it
    // matters depends on the other filter, even for a zero weight.
    static void FilteredComparisons()
    {
        try
        {
            for (int mode = 0; mode < 3; mode++)
            {
                if (mode == 2) RangeCache.KeepNothing();
                else RangeCache.KeepAlways(mode == 1);
                var b = new Book();
                for (int i = 1; i <= 320; i++)
                {
                    b.Set($"A{i}", 0).Set($"B{i}", 0).Set($"C{i}", 0)
                        .F($"D{i}", $"=STDEV.S(A{i}:C{i})").Set($"F{i}", 0).Set($"G{i}", 1)
                        .F($"E{i}", $"=SUMPRODUCT((D$1:D$320>=D{i})*(F$1:F$320<5)*G$1:G$320)");
                }
                b.Set("A1", 6.4).Set("B1", 5.4).Set("C1", 8.4)
                    .Set("A2", 7.7).Set("B2", 8.7).Set("C2", 5.7).Set("F2", 7).Set("G2", 0)
                    .F("H1", "=IFERROR(N(E1),-711)")
                    .F("H2", "=SUMPRODUCT((D1:D320>=D1)*(F1:F320<5))")
                    .F("H3", "=SUMIFS(G1:G320,D1:D320,\">=\"&D1,F1:F320,\"<5\")")
                    .F("H4", "=COUNTIFS(D1:D320,\">=\"&D1,F1:F320,\"<5\")")
                    .F("H5", "=AVERAGEIFS(G1:G320,D1:D320,\">=\"&D1,F1:F320,\"<5\")")
                    .F("H6", "=SUMPRODUCT((ROUND(D1:D320,8)>=ROUND(D1,8))*(F1:F320<5)*G1:G320)");
                void Check(bool usable, double weight)
                {
                    b.Calc();
                    foreach (string cell in new[] { "E1", "H1", "H2", "H3", "H4", "H5" })
                    {
                        T.True(b.Usable(cell) == usable, $"mode {mode} {cell} usable={usable} weight={weight}");
                        if (usable) T.True(b.V(cell).IsNumber && b.V(cell).Number == (cell is "H2" or "H4" ? 1 : weight), cell);
                    }
                    T.True(b.Usable("H6") && b.V("H6").Number == weight, "rounded comparison");
                }
                Check(true, 1);
                b.Set("G1", -1.25);
                Check(true, -1.25);
                b.Set("F2", 0);
                Check(false, -1.25);
                b.Set("C1", 18.4);
                Check(true, -1.25);
                b.Set("C1", 8.4);
                Check(false, -1.25);
                b.Set("F2", 7);
                Check(true, -1.25);
                b.F("G2", "=1/0").Calc();
                T.True(!b.V("E1").IsNumber, "a filtered row still contributes an error");

                var q = new Book();
                for (int i = 1; i <= 64; i++)
                    q.Set($"A{i}", 10 * i).Set($"C{i}", 1).Set($"D{i}", 0).Set($"E{i}", 1);
                q.F("D1", "=LN(4)").Set("D2", 1.3862943611198);
                foreach (string weight in new[] { "", "*E1:E64" })
                {
                    string sum = $"SUMPRODUCT((D1:D64>=D1)*(C1:C64<5){weight})";
                    q.F("G1", $"=OFFSET(A1,{sum},0)").F("G2", $"=OFFSET(A1,{sum}+D1-0.3862943611198,0)").Calc();
                    T.True(q.Usable("G1") && q.V("G1").Number == 20, "stable count as an offset");
                    T.True(!q.Usable("G2"), "count must not hide a second uncertain choice");
                }
            }
        }
        finally { RangeCache.KeepAlways(false); }
    }

    static void SavedFilterTotals()
    {
        const int n = 320;
        var b = new Book();
        b.W.BeginLoad();
        for (int i = 1; i <= n; i++)
            b.Set($"A{i}", i).Set($"B{i}", i == 1 ? 3 : 1).Set($"C{i}", 0);

        // A formula elsewhere in a column does not turn the weights into
        // calculated values. The final two controls agree with the file.
        b.F("B321", "=SUM(B1:B320)").F("C321", "=AVERAGE(C1:C320)");
        string[] formulas = [
            "=SUMPRODUCT((A1:A320>=A1)*(C1:C320<5)*B1:B320)",
            "=SUMPRODUCT((A1:A320>=A1)*(C1:C320<5))",
            "=SUMIF(A1:A320,\">=\"&A1,B1:B320)",
            "=SUMIFS(B1:B320,A1:A320,\">=\"&A1,C1:C320,\"<5\")",
            "=AVERAGEIFS(B1:B320,A1:A320,\">=\"&A1,C1:C320,\"<5\")",
            "=COUNTIFS(A1:A320,\">=\"&A1,C1:C320,\"<5\")"];
        double[] expected = [322, 320, 322, 322, 322.0 / n, 320];
        for (int i = 0; i < formulas.Length; i++)
            b.Saved($"D{i + 1}", formulas[i], Value.Num(expected[i] - 1));
        b.Saved("F1", formulas[0], Value.Num(322)).Saved("F2", formulas[4], Value.Num(Math.BitIncrement(expected[4])));
        b.W.EndLoad();
        T.Same(b.W.VerifySaved().Count, formulas.Length, "different saved selections");
        for (int i = 0; i < formulas.Length; i++)
            T.True(!b.Usable($"D{i + 1}") && b.State($"D{i + 1}").Held, formulas[i]);
        T.True(b.Usable("F1") && b.Usable("F2"), "matching and neighbouring totals");
        b.W.ReleaseHolds();
        for (int i = 0; i < formulas.Length; i++)
            T.True(b.Usable($"D{i + 1}") && b.V($"D{i + 1}").Number == expected[i], formulas[i]);
        b.F("B1", "=1/0").Calc();
        T.True(!b.Usable("D1") && b.V("D1").IsError, "formula replaces weight");
        b.Set("B1", -2).Calc();
        T.True(b.Usable("D1") && b.V("D1").Number == 317, "literal replaces formula");
        b.Set("C1", 5).Calc();
        T.True(b.Usable("D1") && b.V("D1").Number == 319, "changed filter after release");
    }

    static void SavedPositions()
    {
        var b = new Book();
        b.W.BeginLoad();
        for (int i = 1; i <= 101; i++) b.Set($"A{i}", i);
        string[] cases = [
            "RANK(A51,A1:A101)", "RANK.EQ(A51,A1:A101)", "RANK.AVG(A51,A1:A101)",
            "MATCH(A51,A1:A101,0)", "XMATCH(A51,A1:A101)",
            "PERCENTRANK(A1:A101,A51)", "PERCENTRANK.INC(A1:A101,A51)", "PERCENTRANK.EXC(A1:A101,A51)"];
        for (int i = 0; i < cases.Length; i++)
        {
            double right = i < 5 ? 51 : 0.5;
            b.Saved($"B{i+1}", cases[i], Value.Num(right - (i < 5 ? 1 : 0.001)));
            b.Saved($"C{i+1}", cases[i], Value.Num(right));
            b.F($"D{i+1}", $"=IFERROR(N(B{i+1}),-7)");
        }
        b.W.EndLoad();
        b.W.VerifySaved();
        for (int i = 1; i <= cases.Length; i++)
            T.True(b.State($"B{i}").Held && !b.Usable($"D{i}") && b.Usable($"C{i}"), cases[i-1]);
        b.W.ReleaseHolds();
        for (int i = 1; i <= cases.Length; i++)
            T.True(b.Usable($"B{i}") && b.Usable($"D{i}") && b.V($"D{i}").Number == (i <= 5 ? 51 : 0.5),
                cases[i-1]);
    }

    static void NumericUnique()
    {
        T.Covers("UNIQUE");
        foreach (int n in new[] { 63, 64, 65, 321 })
        {
            var expected = new List<(ValueKind, long, string, CellState)>();
            try
            {
                foreach (bool scan in new[] { true, false })
                {
                    if (scan) RangeCache.KeepNothing();
                    else RangeCache.KeepAlways(false);
                    int seen = 0;
                    var b = new Book();
                    for (int r = 1; r <= n; r++)
                        b.Set($"A{r}", r % 3).Set($"B{r}", r % 7).Set($"C{r}", r % 2);
                    b.Set("A1", 8).Set("A2", Math.BitIncrement(8.0)).Set("A3", -0.0)
                        .Set("A4", Math.ScaleB(1, -958)).Set("A5", 1E300)
                        .F("D1", $"=UNIQUE(A1:A{n})")
                        .F("E1", $"=UNIQUE(A1:C{n})")
                        .F("H1", $"=UNIQUE(A1:A{n},FALSE,TRUE)")
                        .F("I1", $"=UNIQUE(A1:C{n},FALSE,TRUE)")
                        .F("L1", $"=TRANSPOSE(UNIQUE(TRANSPOSE(A1:C{n}),TRUE))")
                        .F("O1", $"=ROWS(UNIQUE(A1:C{n}))")
                        .F("P1", $"=IFERROR(ROWS(UNIQUE(C1:C{n},FALSE,TRUE)),-711)")
                        .F("Q1", "=IFERROR(N(H1),-712)");
                    void Compare()
                    {
                        b.Calc();
                        for (int c = 3; c <= 16; c++)
                            for (int r = 0; r < (c >= 14 ? 1 : n); r++)
                            {
                                var v = b.S.GetValue(r, c);
                                var item = (v.Kind, BitConverter.DoubleToInt64Bits(v.Number),
                                    v.IsText ? v.Text : v.IsError ? v.ToString() : "", b.S.GetState(r, c));
                                if (scan) expected.Add(item);
                                else T.True(item == expected[seen++], $"UNIQUE row {r+1}, column {c+1}");
                            }
                    }
                    Compare();
                    b.Number("D1", 8);
                    b.Number("D2", Math.BitIncrement(8.0));
                    b.Number("P1", -711);
                    b.Set("A2", 8);
                    Compare();
                    b.Number("Q1", b.V("H1").Number);
                    b.Set("B2", "key").Set("A6", true);
                    Compare();
                    b.Set("B2", 2).Set("A6", 0).F("A2", "=8^(1/3)");
                    Compare();
                    b.Set("A2", Math.BitIncrement(8.0));
                    Compare();
                    if (!scan) T.True(seen == expected.Count, "checked every value, spill and eligibility flag");
                }
            }
            finally { RangeCache.KeepAlways(false); }
        }
    }

    static void OverflowLook()
    {
        // The answer is finite. Only the upward uncertainty probe overflows.
        // Falling back to the answer must not inflate the comparison tolerance.
        var b = new Book();
        var context = new EvalContext(b.W, b.W.Calc) { Turn = EvalContext.FarUp };
        double exponent = Math.BitDecrement(1024.0), x = Math.Pow(2, exponent);
        var y = context.Raised(Value.Num(2), Value.Num(exponent), Value.Num(x));
        T.True(y.IsNumber && y.Number == x && context.Around == default, "no allowance from a discarded probe");
        context = new EvalContext(b.W, b.W.Calc) { Turn = EvalContext.FarDown };
        y = context.Raised(Value.Num(2), Value.Num(exponent), Value.Num(x));
        T.True(y.IsNumber && y.Number < x && context.Around.Moved == x - y.Number, "finite probe still counted");
    }

    static void RepeatedMembers()
    {
        T.Covers("STDEV.S MATCH IFERROR N ROUND");
        const int n = 320;
        var baseline = new List<(ValueKind, long, CellState, byte)>();
        try
        {
            // Check all flags against uncached calculation. A displayed
            // first match can be usable for one zero and disputed for another.
            foreach (bool scan in new[] { true, false })
            {
                if (scan) RangeCache.KeepNothing();
                else RangeCache.KeepAlways(false);
                var b = new Book();
                int seen = 0;
                for (int i = 1; i <= n; i++)
                {
                    double a = i % 23;
                    b.Set($"A{i}", a).Set($"B{i}", a + i % 7 + 1).Set($"C{i}", a + 2)
                        .F($"D{i}", $"=STDEV.S(A{i}:C{i})")
                        .F($"E{i}", $"=MATCH(D{i},D$1:D$320,0)")
                        .F($"F{i}", $"=IFERROR(N(E{i}),-711)")
                        .F($"G{i}", $"=ROUND(D{i},8)");
                }
                void Flat(int i, double x) => b.Set($"A{i}", x).Set($"B{i}", x).Set($"C{i}", x);
                Flat(1, 8.6); Flat(240, 7.1); Flat(320, 2.9);
                b.F("H1", "=MATCH(G320,G1:G320,0)").F("H2", "=MATCH(D320,D2:D320,0)")
                    .F("H3", "=MATCH(D240,D1:D320,0)").F("H4", "=IFERROR(N(H3),-712)");

                void Check()
                {
                    b.Calc();
                    for (int c = 3; c <= 7; c++)
                        for (int r = 0; r < (c == 7 ? 4 : n); r++)
                        {
                            var v = b.S.GetValue(r, c);
                            var item = (v.Kind, BitConverter.DoubleToInt64Bits(v.Number), b.S.GetState(r, c), b.S.ColOrNull(c)!.Flags![r]);
                            if (scan) baseline.Add(item);
                            else T.True(item == baseline[seen++], $"same first match and flags at {r+1},{c+1}");
                        }
                }
                Check();
                T.True(b.Usable("E1") && b.V("E1").Number == 1, "first zero is its own first match");
                T.True(b.V("E320").Number == 1 && !b.Usable("E320") && !b.Usable("F320"), "unrounded zero can change rows");
                T.True(b.Usable("H1") && b.V("H1").Number == 1, "explicitly rounded tie");
                b.Set("B1", 8.4);
                Check();
                T.True(b.V("E320").Number == 240 && b.V("H2").Number == 239, "changed first hit and shifted range");
                b.Set("B1", 8.6);
                Check();
                b.Set("A319", 1E12).Set("B319", 1E12 + 300000).Set("C319", 1E12 + 600000);
                Check();
                b.Set("A319", 319 % 23).Set("B319", 319 % 23 + 319 % 7 + 1).Set("C319", 319 % 23 + 2);
                Check();
                T.True(b.Usable("E1") && !b.Usable("F320") && b.Usable("H1"), "restored uncertainty after distant edit");
            }
        }
        finally { RangeCache.KeepAlways(false); }
    }

    static void CloseMembers()
    {
        T.Covers("STDEV.S MATCH XMATCH XLOOKUP VLOOKUP IFERROR N");
        var reference = new List<(ValueKind, long, CellState)>();
        try
        {
            foreach (bool scan in new[] { true, false })
            {
                if (scan) RangeCache.KeepNothing();
                else RangeCache.KeepAlways(false);
                int seen = 0;
                var b = new Book();
                for (int i = 1; i <= 320; i++)
                    b.Set($"A{i}", 1).Set($"B{i}", 2 * i + 7).Set($"C{i}", i)
                        .F($"D{i}", $"=STDEV.S(A{i}:B{i})");
                b.Set("B1", 3).Set("B2", 3.000000001).Set("C1", 20).Set("C2", 20)
                    .Set("A3", 5).Set("B3", 5.006).Set("B4", 3.000000001);
                int[] rows = [1, 2, 4, 5];
                foreach (int i in rows)
                    b.F($"E{i}", $"=MATCH(D{i},D$1:D$320,0)")
                        .F($"F{i}", $"=XMATCH(D{i},D$1:D$320)")
                        .F($"G{i}", $"=XLOOKUP(D{i},D$1:D$320,C$1:C$320)")
                        .F($"H{i}", $"=VLOOKUP(D{i},D$1:D$320,1,FALSE)")
                        .F($"I{i}", $"=IFERROR(N(E{i}),-711)");

                void Check(int position, bool usable)
                {
                    b.Calc();
                    foreach (int i in rows)
                        for (int j = 4; j <= 8; j++)
                        {
                            var v = b.S.GetValue(i - 1, j);
                            var item = (v.Kind, BitConverter.DoubleToInt64Bits(v.Number), b.S.GetState(i - 1, j));
                            if (scan) reference.Add(item);
                            else T.True(item == reference[seen++], $"same result and flags in row {i}, column {j+1}");
                        }
                    T.True(b.V("E2").Number == position && b.V("G2").Number == 20, "check the first row even at equal amounts");
                    foreach (string cell in new[] { "E2", "F2", "G2", "H2", "I2" })
                        T.True(b.Usable(cell) == usable, $"whole-column uncertainty at {cell}");
                    T.True(b.Usable("E5") && b.V("E5").Number == 5, "a separate key still works");
                }
                // Only the third spread changes. Its uncertainty determines
                // whether the first two keys can be taken for one another.
                Check(2, false);
                b.Set("B3", 15);
                Check(2, true);
                b.Set("B3", 5.006);
                Check(2, false);
                b.Set("B4", 3.00000000100001);
                Check(2, false);
                T.True(!b.Usable("I4"), "a neighbour that can move independently");
                b.Set("B4", 3.000000001).Set("B1", 3.000000001);
                Check(1, true);
                if (!scan) T.True(seen == reference.Count, "all positions checked");
            }
        }
        finally { RangeCache.KeepAlways(false); }
    }

    static void ExactMembers()
    {
        T.Covers("MATCH XMATCH VLOOKUP XLOOKUP LN STDEV.S");
        const int n = 320;
        var expected = new List<(ValueKind, long, CellState)>();
        try
        {
            foreach (bool scan in new[] { true, false })
            {
                if (scan) RangeCache.KeepNothing();
                else RangeCache.KeepAlways(false);
                int seen = 0;
                var b = new Book();
                for (int i = 1; i <= n; i++)
                {
                    b.Set($"A{i}", i).Set($"B{i}", i + 3).Set($"C{i}", i * 2);
                    b.F($"D{i}", $"=LN(A{i}+1)").F($"E{i}", $"=A{i}^(1/3)").F($"F{i}", $"=STDEV.S(A{i}:C{i})");
                }
                b.Set("A321", 1E12).Set("B321", 1E12 + 300000);
                b.F("F321", "=STDEV.S(A321:B321)");
                for (int i = 1; i <= 12; i++)
                {
                    b.F($"G{i}", $"=XLOOKUP(E{i},E$1:E$320,B$1:B$320)")
                        .F($"H{i}", $"=VLOOKUP(D{i},D$1:D$320,1,FALSE)")
                        .F($"I{i}", $"=MATCH(D{i},D$1:D$320,0)")
                        .F($"J{i}", $"=XMATCH(F{i},F$1:F$321)")
                        .F($"K{i}", $"=IFERROR(N(G{i}),-711)")
                        .F($"L{i}", $"=IF(H{i}=D{i},3,8)");
                }
                b.F("M1", "=MATCH(F321,F1:F321,0)").F("M2", "=IFERROR(N(M1),-711)");
                void Check()
                {
                    b.Calc();
                    for (int j = 6; j <= 12; j++)
                        for (int r = 0; r < (j == 12 ? 2 : 12); r++)
                        {
                            var v = b.S.GetValue(r, j);
                            var item = (v.Kind, BitConverter.DoubleToInt64Bits(v.Number), b.S.GetState(r, j));
                            if (scan) expected.Add(item);
                            else T.True(item == expected[seen++], $"same value and flags in {r+1},{j+1}");
                        }
                }
                Check();
                T.True(b.Usable("G3") && b.V("G3").Number == 6 && b.Usable("I3") && b.V("I3").Number == 3, "distinct keys");
                b.Set("A3", 1);
                Check();
                T.True(b.Usable("G3") && b.V("G3").Number == 4 && b.V("I3").Number == 1, "duplicate uses first row");
                b.Set("A3", 1.00000000000001);
                Check();
                T.True(!b.Usable("G3") && !b.Usable("K3"), "near neighbours and the IFERROR reader");
                b.Set("B3", 4);
                Check();
                T.True(!b.Usable("G3") && !b.Usable("K3"), "equal values do not prove the same observation");
                b.F("A3", "=1+1E-14");
                Check();
                b.Set("A3", 3).Set("B3", 6);
                Check();
                T.True(b.Usable("G3") && b.Usable("K3") && b.V("K3").Number == 6, "restored key");
                // A spread on a large offset can exceed the largest tracked
                // relative allowance. Make the first row an actual alternative
                // value of the second. The lookup must notice its change of row.
                var c = new Book();
                c.Set("A2", 1E12).Set("B2", 1E12 + 300000).F("D2", "=STDEV.S(A2:B2)");
                c.Calc();
                var up = c.W.Calc.InLook(EvalContext.CoarseUp, c.S, 1, 3).Number;
                var down = c.W.Calc.InLook(EvalContext.CoarseDown, c.S, 1, 3).Number;
                double original = c.V("D2").Number;
                double earlier = Math.Abs(up - original) > Math.Abs(down - original) ? up : down;
                c.Set("D1", earlier).Set("C1", 10).Set("C2", 20);
                for (int i = 3; i <= n; i++) c.F($"D{i}", "=LN(C2)");
                c.F("E1", "=XLOOKUP(D2,D1:D320,C1:C320)").F("F1", "=IFERROR(N(E1),-7)").Calc();
                T.True(c.V("E1").Number == 20 && !c.Usable("E1") && !c.Usable("F1"), $"uncertain offset {up:R} {original:R} {down:R} {c.V("E1").Number} {c.Usable("E1")}");
                if (!scan) T.True(seen == expected.Count, "all positions compared");
            }
        }
        finally { RangeCache.KeepAlways(false); }
    }

    // A joined cut on a calculated column with an independent literal gate.
    // Exercise the normal cache and compare all states with a full scan.
    static void IsolatedCuts()
    {
        var expected = new List<(ValueKind, long, CellState, byte)>();
        try
        {
            foreach (bool scan in new[] { true, false })
            {
                if (scan) RangeCache.KeepNothing();
                else RangeCache.KeepAlways(false);
                var b = new Book();
                for (int i = 1; i <= 320; i++)
                    b.Set($"A{i}", i).Set($"B{i}", i % 5).Set($"C{i}", i % 7)
                        .F($"D{i}", $"=LN(A{i}+1)");
                for (int i = 1; i <= 32; i++)
                {
                    string op = new[] { ">=", ">", "<=", "<" }[(i - 1) % 4];
                    string args = $"D1:D320,\"{op}\"&D{i},C1:C320,\"<5\"";
                    b.F($"E{i}", $"=SUMIFS(B1:B320,{args})")
                        .F($"F{i}", $"=COUNTIFS({args})")
                        .F($"G{i}", $"=IFERROR(N(E{i}),-7)")
                        .F($"H{i}", $"=IFERROR(N(F{i}),-7)");
                }
                int seen = 0;
                void Check()
                {
                    b.Calc();
                    for (int c = 4; c < 8; c++)
                        for (int i = 0; i < 32; i++)
                        {
                            var v = b.S.GetValue(i, c);
                            var read = (v.Kind, BitConverter.DoubleToInt64Bits(v.Number), b.S.GetState(i, c), b.S.ColOrNull(c)!.Flags![i]);
                            if (scan) expected.Add(read);
                            else T.True(read == expected[seen++], $"calculated cut, row {i+1} column {c+1}");
                        }
                }
                Check();
                T.True(b.Usable("E1") && b.Usable("H1"), "isolated threshold");
                b.Set("A30", 1.00000000000001);
                Check();
                T.True(!b.Usable("E1") && !b.Usable("G1"), "moving threshold and zero weight");
                b.Set("A30", 30).Set("C30", Math.BitDecrement(5d));
                Check();
                b.Set("C30", 2).Set("B30", -10);
                Check();
                b.Set("B30", 0).Set("A30", 1);
                Check();
                b.Set("A30", 30);
                Check();
                T.True(b.Usable("E1") && b.Usable("H1"), "restored threshold");
            }
        }
        finally { RangeCache.KeepAlways(false); }
    }

    static void DistinctSelections()
    {
        const int n = 321;
        var b = new Book();
        var keys = new int[n];
        var amount = new double[n];
        var gate = new int[n];
        for (int r = 1; r <= n; r++)
        {
            b.Set($"A{r}", keys[r-1] = 1 + (r * 83) % n).Set($"B{r}", amount[r-1] = (r % 11 - 5) / 4.0)
                .Set($"C{r}", gate[r-1] = r % 8).F($"D{r}", $"=LN(A{r}+1)");
            string test = $"D$1:D$321>=D{r}";
            b.F($"E{r}", $"=SUMPRODUCT(({test})*(C$1:C$321<5)*B$1:B$321)")
                .F($"F{r}", $"=SUMPRODUCT(({test})*(C$1:C$321<5)*6300000)")
                .F($"G{r}", $"=SUM(IF({test},B$1:B$321,0))")
                .F($"H{r}", $"=SUM(IF({test},6300000,0))");
        }
        void Check()
        {
            b.Calc();
            for (int i = 0; i < n; i++)
            {
                double total = 0, filtered = 0;
                int count = 0, chosen = 0;
                for (int j = 0; j < n; j++)
                    if (keys[j] >= keys[i])
                    {
                        total += amount[j]; count++;
                        if (gate[j] < 5) { filtered += amount[j]; chosen++; }
                    }
                double[] expected = [filtered, chosen * 6300000.0, total, count * 6300000.0];
                for (int j = 0; j < expected.Length; j++)
                {
                    string addr = $"{(char)('E'+j)}{i+1}";
                    T.True(b.Usable(addr) && b.V(addr).IsNumber && b.V(addr).Number == expected[j], addr);
                }
            }
        }
        Check();
        b.Set("B320", amount[319] = -31.5).Set("C100", gate[99] = 7);
        Check();
        (keys[5], keys[199]) = (keys[199], keys[5]);
        b.Set("A6", keys[5]).Set("A200", keys[199]);
        Check();

        // A replay can select the same number of rows and give the same
        // total while exchanging two observations across the cutoff.
        for (int r = 1; r <= n; r++)
            b.Set($"D{r}", -r).Set($"C{r}", 1).Set($"B{r}", 1);
        b.Set("D321", 0.5).F("D1", "=SUM(1E16,1,-1E16)").F("D320", "=1-D1");
        b.F("J1", "=IFERROR(N(E321),-7)").Calc();
        foreach (string addr in new[] { "E321", "F321", "G321", "H321", "J1" })
            T.True(!b.Usable(addr), addr);
        b.Set("D1", 1).Calc();
        foreach (string addr in new[] { "E321", "F321", "G321", "H321", "J1" })
            T.True(b.Usable(addr), addr);
    }

    static void ConditionalColumns()
    {
        try
        {
            foreach (bool ordinary in new[] { false, true })
            {
                if (ordinary) RangeCache.KeepNothing();
                var b = new Book();
                const int n = 320;
                double[] amounts = new double[n];
                int[] keys = new int[n];
                for (int i = 0; i < n; i++)
                    b.Set($"A{i + 1}", keys[i] = (i * 7) % 13).Set($"B{i + 1}", amounts[i] = (i % 9 - 4) / 4.0)
                        .F($"D{i + 1}", $"=LN(A{i + 1}+1)");
                b.F("B321", "=SUM(B1:B320)");
                string[] ops = [">", ">=", "<", "<="];
                for (int i = 1; i <= 52; i++)
                    for (int k = 0; k < ops.Length; k++)
                        b.F($"{(char)('E' + k)}{i}", $"=SUM(IF(D$1:D$320{ops[k]}D{i},B$1:B$320,0))");
                void Check()
                {
                    b.Calc();
                    for (int i = 0; i < 52; i++)
                        for (int k = 0; k < ops.Length; k++)
                        {
                            double sum = 0;
                            for (int j = 0; j < n; j++)
                                if (k switch { 0 => keys[j] > keys[i], 1 => keys[j] >= keys[i],
                                    2 => keys[j] < keys[i], _ => keys[j] <= keys[i] }) sum += amounts[j];
                            string cell = $"{(char)('E' + k)}{i + 1}";
                            T.True(b.Usable(cell) && b.V(cell).IsNumber && b.V(cell).Number == sum, cell);
                        }
                }
                Check();
                b.Set("B320", amounts[319] = -3.5);
                Check();
                b.Set("A320", keys[319] = 17);
                Check();
                b.F("B320", "=1/0").Calc();
                T.True(!b.V("E1").IsNumber && !b.Usable("E1"), "error in selected row");
                b.Set("B320", amounts[319] = 0);
                Check();

                // Distinct keys do not justify saving one bitmap per row.
                // Addition must still take place in the original sheet order,
                // including zeros, with the usual full sum under cancellation.
                var distinct = new Book();
                for (int i = 1; i <= n; i++) distinct.Set($"A{i}", i).Set($"B{i}", 0);
                distinct.Set("B2", 1E16).Set("B3", 1).Set("B4", -1E16);
                for (int i = 1; i <= 16; i++)
                    distinct.F($"C{i}", $"=SUM(IF(A1:A320>A{i},B1:B320,0))");
                distinct.Calc();
                T.True(distinct.V("C1").IsNumber && distinct.V("C1").Number == 1, "cancelled terms");
                distinct.Set("B3", -0.25).Calc();
                T.True(distinct.V("C1").IsNumber && distinct.V("C1").Number == -0.25, "new middle term");
            }
        }
        finally { RangeCache.KeepAlways(false); }
    }

    static void DisputedFilter()
    {
        var b = new Book();
        for (int i = 1; i <= 321; i++)
            b.Set($"A{i}", -1).Set($"B{i}", i == 1 || i == 320 ? 1 : 0).Set($"C{i}", 1);
        // Two observations can exchange places while the total stays at 1.
        // The count's second criterion excludes one of them so the count changes.
        b.Set("C320", 2);
        b.F("A1", "=SUM(1E16,1,-1E16)").F("A320", "=1-A1").Set("A321", 0.5);
        string[] formulas = [
            "SUM(IF(A1:A321>A321,B1:B321,0))", "SUMIF(A1:A321,\">\"&A321,B1:B321)",
            "SUMIFS(B1:B321,A1:A321,\">\"&A321,C1:C321,\">0\")",
            "COUNTIFS(A1:A321,\">\"&A321,C1:C321,\"<2\")",
            "AVERAGEIFS(B1:B321,A1:A321,\">\"&A321,C1:C321,\">0\")"];
        for (int i = 0; i < formulas.Length; i++)
            b.F($"D{i+1}", "=" + formulas[i]).F($"E{i+1}", $"=IFERROR(N(D{i+1}),-7)")
                .F($"F{i+1}", $"=IFERROR(N({formulas[i]}),-7)");
        void Check(bool usable)
        {
            b.Calc();
            for (int i = 1; i <= formulas.Length; i++)
                foreach (char c in "DEF")
                {
                    string cell = $"{c}{i}";
                    T.True(b.Usable(cell) == usable && b.V(cell).IsNumber && b.V(cell).Number == 1,
                        $"{cell} expected 1 usable={usable}, got {b.V(cell)} usable={b.Usable(cell)}");
                }
        }
        Check(false);
        b.Set("A1", 1);
        Check(true);
        b.F("A1", "=SUM(1E16,1,-1E16)");
        Check(false);
    }

    static void TiedCriteria()
    {
        // Excel chooses 5.4 and -5.4. Here both copies of 8.7 pass the test.
        // Neither changing only one of them nor admitting the entire tie detects this.
        var b = new Book();
        (double, double, double)[] inputs = [(6.4,5.4,8.4), (7.7,8.7,5.7), (5.7,3.7,6.7), (5.7,8.7,7.7)];
        for (int r = 1; r <= inputs.Length; r++)
        {
            var (x, y, z) = inputs[r - 1];
            b.Set($"A{r}", x).Set($"B{r}", y).Set($"C{r}", z)
                .F($"D{r}", $"=STDEV.S(A{r}:C{r})").F($"E{r}", $"=-B{r}").F($"F{r}", $"=ROUND(D{r},8)");
        }
        b.F("H1", "=MAXIFS(B1:B4,D1:D4,\"<=\"&D1)").F("H2", "=MINIFS(E1:E4,D1:D4,\"<=\"&D1)")
            .F("I1", "=IFERROR(N(H1),-77)").F("I2", "=IFERROR(N(H2),-77)")
            .F("J1", "=MAXIFS(B1:B4,F1:F4,\"<=\"&F1)").F("J2", "=MINIFS(E1:E4,F1:F4,\"<=\"&F1)")
            .F("K1", "=MAXIFS(B1:B4,D1:D4,\"<=\"&D1,B1:B4,\">20\")")
            .F("K2", "=MAXIFS(B1:B4,D1:D4,\"<8\")")
            .F("L1", "=COUNTIFS(D1:D2,\">\"&D1,D3:D4,\">\"&D1)")
            .F("L2", "=SUMIFS(B1:B2,D1:D2,\">\"&D1,D3:D4,\">\"&D1)")
            .F("L3", "=IFERROR(AVERAGEIFS(B1:B2,D1:D2,\">\"&D1,D3:D4,\">\"&D1),0)");
        foreach (double change in new[] { 8.4, 18.4, 8.4 })
        {
            b.Set("C1", change).Calc();
            for (int i = 1; i <= 2; i++)
            {
                double want = i == 1 ? 8.7 : -8.7;
                T.True(b.Usable($"H{i}") == (change > 10) && b.Usable($"I{i}") == (change > 10), $"eligibility of H{i} and its reader at {change}");
                T.True(b.V($"H{i}").IsNumber && b.V($"H{i}").Number == want, $"display of H{i}");
                T.True(b.Usable($"J{i}") && b.V($"J{i}").Number == want, $"rounded J{i}");
            }
            foreach (string address in new[] { "L1", "L2", "L3" })
                T.True(b.Usable(address) == (change > 10), $"both comparisons can move at {address}, C1={change}");
            T.True(b.Usable("K1") && b.V("K1").Number == 0 && b.Usable("K2") && b.V("K2").Number == 8.7, "unaffected controls");
        }

        // Excel can admit just part of a group which is tied here, and
        // obtain a mean of 6.6 rather than 5.2. Rounding is an explicit choice.
        var a = new Book();
        inputs = [(2.6,4.8,6.3), (2.6,6.3,4.1), (4.7,6.9,3.2), (5.6,3.4,7.1),
                  (5.8,2.1,3.6), (6.2,7.7,4.0), (8.9,5.2,7.4)];
        for (int r = 1; r <= inputs.Length; r++)
        {
            var (x, y, z) = inputs[r - 1];
            a.Set($"A{r}", x).Set($"B{r}", y).Set($"C{r}", z)
                .F($"D{r}", $"=STDEV.S(A{r}:C{r})").F($"E{r}", $"=ROUND(D{r},8)");
        }
        a.F("G1", "=AVERAGEIF(D1:D7,\">=\"&D7,B1:B7)")
            .F("G2", "=AVERAGEIFS(B1:B7,D1:D7,\"=\"&D7)")
            .F("G3", "=IFERROR(N(G1),-77)")
            .F("G4", "=AVERAGEIF(E1:E7,\">=\"&E7,B1:B7)").Calc();
        foreach (string address in new[] { "G1", "G2", "G3" })
            T.True(!a.Usable(address) && a.V(address).IsNumber, $"split mean and reader at {address}");
        T.True(a.Usable("G4") && a.V("G4").Number == 5.2, "rounded mean");

    }

    static void Statistics()
    {
        T.Covers("SUM AVERAGE COUNT COUNTA COUNTBLANK MIN MAX STDEV.S STDEV VAR.S VAR STDEV.P STDEVP VAR.P VARP MEDIAN SUMSQ DEVSQ AVEDEV " +
                 "GEOMEAN HARMEAN PRODUCT SKEW SKEW.P KURT LARGE SMALL RANK RANK.EQ RANK.AVG PERCENTILE PERCENTILE.INC PERCENTILE.EXC " +
                 "QUARTILE QUARTILE.INC QUARTILE.EXC PERCENTRANK PERCENTRANK.INC TRIMMEAN STANDARDIZE FISHER FISHERINV MODE MODE.SNGL");
        var b = Data();
        b.IsNear("=SUM(A1:A40)", R("sum_x"));
        b.IsNear("=AVERAGE(A1:A40)", R("mean_x"));
        b.IsNear("=STDEV.S(A1:A40)", R("sd_x")); b.IsNear("=STDEV(A1:A40)", R("sd_x"));
        b.IsNear("=VAR.S(A1:A40)", R("var_x")); b.IsNear("=VAR(A1:A40)", R("var_x"));
        b.IsNear("=STDEV.P(A1:A40)", R("sdp_x")); b.IsNear("=STDEVP(A1:A40)", R("sdp_x"));
        b.IsNear("=VAR.P(A1:A40)", R("varp_x")); b.IsNear("=VARP(A1:A40)", R("varp_x"));
        b.IsNear("=MEDIAN(A1:A40)", R("median_x")); b.IsNumber("=MIN(A1:A40)", R("min_x")); b.IsNumber("=MAX(A1:A40)", R("max_x"));
        b.IsNumber("=COUNT(A1:A40)", 40); b.IsNumber("=COUNT(A1:D40)", 120); b.IsNumber("=COUNTA(A1:D40)", 160); b.IsNumber("=COUNTBLANK(A1:E40)", 40);
        b.IsNear("=SUMSQ(A1:A40)", R("sumsq_x")); b.IsNear("=DEVSQ(A1:A40)", R("devsq_x")); b.IsNear("=AVEDEV(A1:A40)", R("avedev_x"));
        b.IsNear("=GEOMEAN(A1:A40)", R("geomean_x")); b.IsNear("=HARMEAN(A1:A40)", R("harmean_x")); b.IsNear("=PRODUCT(A1:A5)", R("product_x5"));
        b.IsNear("=SKEW(A1:A40)", R("skew_x"), 1e-11); b.IsNear("=SKEW.P(A1:A40)", R("skewp_x"), 1e-11); b.IsNear("=KURT(A1:A40)", R("kurt_x"), 1e-11);
        b.IsNumber("=LARGE(A1:A40,3)", R("large3_x")); b.IsNumber("=SMALL(A1:A40,5)", R("small5_x"));
        b.IsNumber("=RANK(D7,D1:D40)", R("rank_desc_k7")); b.IsNumber("=RANK.EQ(D7,D1:D40,1)", R("rank_asc_k7"));
        b.IsNumber("=RANK.AVG(D7,D1:D40)", R("rankavg_desc_k7")); b.IsNumber("=RANK.AVG(D7,D1:D40,1)", R("rankavg_asc_k7"));
        b.IsNear("=PERCENTILE.INC(A1:A40,0.9)", R("pct_inc_90")); b.IsNear("=PERCENTILE(A1:A40,0.33)", R("pct_inc_33")); b.IsNear("=PERCENTILE.EXC(A1:A40,0.9)", R("pct_exc_90"));
        b.IsNear("=QUARTILE.INC(A1:A40,1)", R("q1_inc")); b.IsNear("=QUARTILE(A1:A40,3)", R("q3_inc"));
        b.IsNear("=QUARTILE.EXC(A1:A40,1)", R("q1_exc")); b.IsNear("=QUARTILE.EXC(A1:A40,3)", R("q3_exc"));
        b.IsNumber("=QUARTILE(A1:A40,0)", R("min_x")); b.IsNumber("=QUARTILE(A1:A40,4)", R("max_x")); b.IsNear("=QUARTILE(A1:A40,2)", R("median_x"));
        b.IsNumber("=PERCENTRANK.INC(A1:A40,A10)", R("percentrank_x10"));
        b.IsNumber("=PERCENTRANK(A1:A40," + R("between").ToString("R", CultureInfo.InvariantCulture) + ")", R("percentrank_between"));
        b.IsNear("=TRIMMEAN(A1:A40,0.2)", R("trimmean_20"));
        b.IsNear("=STANDARDIZE(A1,AVERAGE(A1:A40),STDEV.S(A1:A40))", R("standardize_x1"), 1e-11);
        b.IsNear("=FISHER(0.6)", R("fisher_06")); b.IsNear("=FISHERINV(0.8)", R("fisherinv_08"));
        b.IsNumber("=MODE(D1:D40)", R("mode_k")); b.IsNumber("=MODE.SNGL(D1:D40)", R("mode_k"));

        // Text and empty cells in a range are passed over; a value written into the formula must be a number.
        b.IsNear("=AVERAGE(A1:A40,C1:C40,E1:E40)", R("mean_x"));
        b.IsNear("=SUM(A1:A40,C1:C40)", R("sum_x"));
        b.IsNumber("""=SUM("3",4,TRUE)""", 8);
        b.IsError("""=AVERAGE(A1:A40,"x")""", ErrorCode.Value);
        b.IsNear("=AVERAGE(A:A)", R("mean_x")); b.IsNear("=STDEV.S(A:A)", R("sd_x")); b.IsNumber("=COUNT(A:D)", 120);
        b.IsError("=AVERAGE(E1:E40)", ErrorCode.Div0); b.IsError("=STDEV.S(A1)", ErrorCode.Div0); b.IsNumber("=SUM(E1:E40)", 0);
        b.IsError("=LARGE(A1:A40,41)", ErrorCode.Num); b.IsError("=RANK(1000,D1:D40)", ErrorCode.NA);
        // An error in the range is the answer.
        b.Set("F1", 1).F("F2", "=1/0").Set("F3", 3);
        b.IsError("=SUM(F1:F3)", ErrorCode.Div0); b.IsError("=AVERAGE(F1:F3)", ErrorCode.Div0); b.IsNumber("=COUNT(F1:F3)", 2);
    }

    /// <summary>
    /// The reference values were worked out in exact arithmetic (fractions) from the numbers as the sheet holds them.
    /// Adding the numbers one after another, as Excel does, loses the last figures of the total and of the mean. Here
    /// both are right to the last figure, and so is everything that measures distances from the mean.
    /// </summary>
    static void HundredThousand()
    {
        T.Covers("SUM AVERAGE DEVSQ VAR.S STDEV.S STDEV.P AVEDEV SKEW SKEW.P KURT SLOPE INTERCEPT CORREL COVARIANCE.S STEYX");
        var b = new Book();
        const int n = 100000;
        double seed = 12345, inOrder = 0;
        for (int r = 0; r < n; r++)
        {
            seed = (seed * 1103515245 + 12345) % 2147483648;
            double x = r == 0 ? 98.5 : Math.Floor((50 + 50 * (seed / 2147483648)) * 10 + 0.5) / 10;
            double y = 3 + 0.25 * x + ((r * 37) % 11 - 5) / 10.0;
            b.S.SetNumber(r, 0, x);
            b.S.SetNumber(r, 1, y);
            inOrder += x;
        }
        T.True(inOrder == 7477909.60000012 && inOrder / n != 74.779096, $"added in order, the test's own numbers lose figures: {inOrder:R}");
        b.IsNumber("=SUM(A1:A100000)", 7477909.6); b.IsNumber("=SUM(A:A)", 7477909.6);
        b.IsNumber("=AVERAGE(A1:A100000)", 74.779096); b.IsNumber("=AVERAGE(A:A)", 74.779096);
        const double last = 4e-16;      // two units in the last place
        b.IsNear("=DEVSQ(A1:A100000)", 21046133.14227840002730208, last);
        b.IsNear("=VAR.S(A1:A100000)", 210.4634360571445717187380, last);
        b.IsNear("=STDEV.S(A1:A100000)", 14.50735799713871304859751, last);
        b.IsNear("=STDEV.S(A:A)", 14.50735799713871304859751, last);
        b.IsNear("=STDEV.P(A1:A100000)", 14.50728546016738447335249, last);
        b.IsNear("=AVEDEV(A1:A100000)", 12.56130324240000003056814, last);
        // The sums of cubes and fourth powers cancel: a little is lost in the cubing itself.
        b.IsNear("=SKEW(A1:A100000)", 0.02254912251993433504517191, 1e-13);
        b.IsNear("=SKEW.P(A1:A100000)", 0.02254878428168720600732996, 1e-13);
        b.IsNear("=KURT(A1:A100000)", -1.202556403339301973014068, 1e-14);
        b.IsNear("=SLOPE(B1:B100000,A1:A100000)", 0.2499815712379001906964513, 2e-15);
        b.IsNear("=INTERCEPT(B1:B100000,A1:A100000)", 3.001376086170222784873134, 2e-14);
        b.IsNear("=CORREL(A1:A100000,B1:B100000)", 0.9962197896444557757106074, last);
        b.IsNear("=COVARIANCE.S(A1:A100000,B1:B100000)", 52.61198043369233738499738, 2e-15);
        b.IsNear("=STEYX(B1:B100000,A1:A100000)", 0.3162317640115347472727890, 1e-13);
        // A z score reads the mean as AVERAGE gives it.
        b.F("D2", "=(A2-AVERAGE(A$1:A$100000))/STDEV.S(A$1:A$100000)");
        b.Calc();
        double z = (b.V("A2").Number - 74.779096) / b.Eval("=STDEV.S(A1:A100000)", "D3").Number;
        b.Number("D2", z);
    }

    static void NoSpread()
    {
        T.Covers("STDEV.S STDEV.P VAR.S VAR.P DEVSQ AVEDEV SKEW KURT CORREL SLOPE SUM");
        var b = new Book();
        // Three tenths do not add up to three times a tenth in binary: the mean of 0.1, 0.1, 0.1 is not exactly 0.1.
        for (int r = 0; r < 1000; r++) { b.S.SetNumber(r, 0, 0.1); b.S.SetNumber(r, 1, r); b.S.SetNumber(r, 2, 1e15 + 0.3); }
        foreach (string range in new[] { "A1:A3", "A1:A7", "A1:A1000", "C1:C1000" })
        {
            b.IsNumber($"=STDEV.S({range})", 0); b.IsNumber($"=STDEV.P({range})", 0); b.IsNumber($"=VAR.S({range})", 0); b.IsNumber($"=VAR.P({range})", 0);
            b.IsNumber($"=DEVSQ({range})", 0); b.IsNumber($"=AVEDEV({range})", 0);
            b.IsError($"=SKEW({range})", ErrorCode.Div0);
        }
        b.IsError("=KURT(A1:A1000)", ErrorCode.Div0);
        b.IsError("=CORREL(A1:A1000,B1:B1000)", ErrorCode.Div0); b.IsError("=CORREL(B1:B1000,A1:A1000)", ErrorCode.Div0);
        b.IsError("=SLOPE(B1:B1000,A1:A1000)", ErrorCode.Div0); b.IsNumber("=SLOPE(A1:A1000,B1:B1000)", 0);
        // The mean of numbers that are all the same is that number, though three tenths do not add up to 0.3.
        b.IsNumber("=AVERAGE(A1:A3)", 0.1); b.IsNumber("=AVERAGE(A1:A1000)", 0.1); b.IsNumber("=AVERAGE(0.1,0.1,0.1)", 0.1);
    }

    /// <summary>
    /// Rules of Excel's that decide what a formula shows where a number is a rounding step away from another.
    /// </summary>
    static void EdgeOfRounding()
    {
        T.Covers("SUM AVERAGE MATCH IF");
        var b = new Book();
        // Comparisons read numbers to fifteen significant figures.
        b.IsLogical("=0.1+0.2=0.3", true); b.IsLogical("=1.1*1.1=1.21", true); b.IsLogical("=0.1+0.2<>0.3", false);
        b.IsLogical("=0.3<0.1+0.2", false); b.IsLogical("=0.3>=0.1+0.2", true); b.IsLogical("=0.1+0.2<=0.3", true);
        b.IsText("=IF(0.1+0.2=0.3,\"same\",\"differs\")", "same");
        b.IsLogical("=1=1.00000000000001", false);          // these differ in the fifteenth figure
        b.IsLogical("=1=1.000000000000001", true);          // and these only in the sixteenth
        b.IsLogical("=1<1.00000000000001", true); b.IsLogical("=1<1.000000000000001", false);
        b.IsLogical("=123456789012345=123456789012346", false);
        b.IsLogical("=-0.3=-(0.1+0.2)", true);
        // A number exactly half way between two fifteen-figure numbers goes away from zero: 1+1/32768 is 1.000030517578125.
        b.IsLogical("=1+1/32768=1.00003051757813", true); b.IsLogical("=1+1/32768=1.00003051757812", false);
        b.IsLogical("=-(1+1/32768)=-1.00003051757813", true);
        // Lookups compare exactly.
        b.F("A1", "=0.1+0.2").Set("A2", 0.3);
        b.IsError("=MATCH(0.3,A1:A1,0)", ErrorCode.NA); b.IsNumber("=MATCH(0.3,A1:A2,0)", 2);
        b.IsLogical("=A1=A2", true);
        // An array of comparisons follows the rule too.
        b.IsNumber("=SUM((A1:A2=0.3)*1)", 2);

        // A formula's last + or - outside brackets gives 0 for an answer a rounding step from nothing.
        b.IsNumber("=0.1+0.2-0.3", 0); b.IsNumber("=(0.1+0.2-0.3)", 5.551115123125783e-17);
        b.IsNumber("=1-0.9-0.1", 0); b.IsNumber("=(1-0.9-0.1)", -2.7755575615628914e-17);
        b.IsNumber("=-0.3+0.1+0.2", 0); b.IsNumber("=43.1-43.2+1", 0.8999999999999986);
        b.IsNumber("=(0.1+0.2-0.3)*1", 5.551115123125783e-17); b.IsNumber("=0.1+0.2-0.3+0", 5.551115123125783e-17);
        b.Set("C1", 0.1).Set("C2", 0.2).Set("C3", -0.3);
        b.IsNumber("=C1+C2+C3", 0); b.IsNumber("=(C1+C2+C3)", 5.551115123125783e-17);
        // So does SUM's last addition, and AVERAGE with it.
        b.IsNumber("=SUM(0.1,0.2,-0.3)", 0); b.IsNumber("=AVERAGE(0.1,0.2,-0.3)", 0); b.IsNumber("=SUM(0.1,0.2,-0.3)+1", 1);
        b.IsNumber("=SUM(C1:C3)", 0); b.IsNumber("=AVERAGE(C1:C3)", 0); b.IsNumber("=SUM(C1:C2,C3)", 0); b.IsNumber("=SUM(C3,C1:C2)", 0);
        // In Excel 1E+16 swallows a 1 twice over, unless it comes last. Here a total does not depend on the order, and AVERAGE is the mean of it.
        b.Set("D1", 1).Set("D2", 1);
        b.IsNumber("=SUM(1E+16,D1:D2)", 10000000000000002.0); b.IsNumber("=SUM(D1:D2,1E+16)", 10000000000000002.0);
        b.IsNumber("=AVERAGE(1E+16,D1:D2)", 3333333333333334.0); b.IsNumber("=AVERAGE(1E+16,1,1)", 3333333333333334.0);

        // Excel keeps no number nearer to nothing than 2.2250738585072E-308.
        b.IsNumber("=1E-300*1E-10", 0); b.IsError("=1/(1E-300*1E-10)", ErrorCode.Div0);
        b.IsNumber("=2.2250738585073E-308*1", 2.2250738585073e-308); b.IsNumber("=2.2250738585072E-308*1", 0);
        // The left side of an operator is read first.
        b.IsError("=\"abc\"-NA()", ErrorCode.Value); b.IsError("=NA()-\"abc\"", ErrorCode.NA); b.IsError("=1/0+NA()", ErrorCode.Div0);
    }

    static void GrowingColumn()
    {
        T.Covers("SUM COUNTA MIN MAX AVERAGE");
        var b = new Book();
        for (int i = 1; i <= 520; i++) b.Set($"A{i}", (i % 13 - 6) / 10.0);
        b.Set("A64", 1e16).Set("A65", 1).Set("A66", -1e16);
        b.Set("A97", false).Set("A98", "99").Clear("A99");
        b.S.SetValue(110, 0, Value.Err(ErrorCode.Div0));
        b.S.SetValue(111, 0, Value.Err(ErrorCode.NA));
        b.Calc();
        var cache = new RangeCache(b.W);
        void Check(int start, int end)
        {
            var area = new RangeArea(b.S, start, 0, end, 0);
            var sameOrder = Agg.New();
            Scanner.Scan(area, ref sameOrder);
            var fast = cache.Get(area).A;
            T.True(sameOrder.Equals(fast), $"range A{start+1}:A{end+1}");
        }
        for (int row = 62; row < 520; row++) Check(0, row);
        T.True(cache.HeldNow != 0, "a repeated growing column kept a checkpoint");
        T.True(cache.Get(new RangeArea(b.S, 0, 0, 519, 0)).A.Error == ErrorCode.Div0, "first error");
        // A change inside the earlier prefix makes it unsafe to resume,
        // even if the next full range has never been requested.
        b.Set("A1", 77);
        Check(0, 520);
        b.Set("A111", 0);
        Check(0, 521);
        b.Set("A112", 5);
        for (int i = 0; i <= 2; i++)
        {
            cache.Clear();
            for (int row = 380; row >= 64; row--) Check(i, row);
            b.Set("A260", 7 + i);
            for (int row = 65; row <= 400; row++) Check(i, row);
        }
        // The last prefix may be present without having been scanned.
        cache.Clear();
        cache.Get(new RangeArea(b.S, 0, 0, 410, 0));
        Check(0, 411);
        cache.Clear();
        T.True(cache.HeldNow == 0, "released checkpoint storage");
        // Visit the ends in both directions, intervening writes and a
        // different origin, then make the same range a calculated column.
        for (int j = 520; j < 8192; j++)
            b.S.SetNumber(j, 0, j % 257 == 0 ? 1e16 : j % 257 == 2 ? -1e16 : j / 17.0);
        for (int j = 8191; j > 3700; j--) Check(3, j);
        b.S.SetNumber(1023, 0, -12345);
        for (int j = 3634; j < 4034; j++) Check(3, j);
        b.S.SetText(1023, 0, "12");
        Check(3, 7171);
        Check(3, 7167);
        b.F("A256", "=1/0").Calc();
        Check(3, 7204);
        Check(3, 7203);
        // A spill child may have no formula of its own. Do not keep a
        // checkpoint there, even when that whole spill is currently usable.
        var spill = new Book();
        spill.F("A1", "=SEQUENCE(520,2)").F("C1", "=SUM(B1:B520)").Calc();
        var separate = new RangeCache(spill.W);
        foreach (int end in new[] { 510, 511, 519 })
        {
            var stats = separate.Get(new RangeArea(spill.S, 0, 1, end, 1));
            T.True(stats.A.Count == end + 1 && separate.HeldNow == 0, "no checkpoint over a spill");
        }
        T.True(spill.Usable("C1") && spill.V("C1").Number == 520 * 521, "child sum");
        spill.F("A1", "=SEQUENCE(260,2)").Calc();
        T.True(spill.Usable("C1") && spill.V("C1").Number == 260 * 261, "smaller spill");
        // Full integration beyond the cache's 4096 entry rollover.
        const int n = 4600;
        var w = new Workbook();
        w.BeginLoad();
        var s = w.AddSheet("Running");
        for (int i = 0; i < n; i++)
        {
            s.SetNumber(i, 0, i + 1);
            s.SetFormula(i, 1, $"=SUM(A$1:A{i + 1})");
        }
        w.EndLoad();
        foreach (int replacement in new[] { 256, -11, 256 })
        {
            s.SetNumber(255, 0, replacement);
            w.Recalculate();
            for (int i = 0; i < n; i++)
            {
                double wanted = (i + 1) * (i + 2) / 2 + (i >= 255 ? replacement - 256 : 0);
                T.True(s.GetValue(i, 1).Number == wanted && s.IsUsable(i, 1), $"running total row {i + 1}");
            }
        }
    }


    static void LongerColumn()
    {
        T.Covers("SUM AVERAGE STDEV.S MEDIAN RANK RANK.AVG COUNTIF SUMIF AVERAGEIF PERCENTILE LARGE SMALL COUNTBLANK MIN MAX");
        var b = Data(times: 3);     // 120 rows: every value three times
        b.IsNear("=SUM(A1:A120)", 3 * R("sum_x")); b.IsNear("=AVERAGE(A1:A120)", R("mean_x")); b.IsNear("=MEDIAN(A1:A120)", R("median_x"));
        b.IsNumber("=MIN(A1:A120)", R("min_x")); b.IsNumber("=MAX(A:A)", R("max_x"));
        b.IsNear("=STDEV.S(A1:A120)", Math.Sqrt(3 * R("devsq_x") / 119));
        b.IsNumber("=RANK(D7,D1:D120)", 3 * (R("rank_desc_k7") - 1) + 1);
        b.IsNumber("=RANK(D7,D1:D120,1)", 3 * (R("rank_asc_k7") - 1) + 1);
        b.IsNumber("""=COUNTIF(D1:D120,">3")""", 3 * R("countif_k_gt3")); b.IsNumber("=COUNTIF(D1:D120,4)", 3 * R("countif_k_eq4"));
        b.IsNumber("""=COUNTIF(D1:D120,"<>2")""", 3 * R("countif_k_ne2"));
        b.IsNumber("""=COUNTIF(C1:C120,"A")""", 3 * R("countif_g_A")); b.IsNumber("""=COUNTIF(C1:C120,"a")""", 3 * R("countif_g_A"));
        b.IsNumber("""=COUNTIF(C:C,"A")""", 3 * R("countif_g_A")); b.IsNumber("""=COUNTIF(A1:A120,"<="&MEDIAN(A1:A120))""", 3 * R("countif_x_le_median"));
        b.IsNear("""=SUMIF(C1:C120,"B",A1:A120)""", 3 * R("sumif_g_B_x")); b.IsNear("""=AVERAGEIF(C1:C120,"C",B1:B120)""", R("averageif_g_C_y"));
        b.IsNear("=SUMIF(D1:D120,3,A1:A120)", 3 * R("sumif_k_eq3_x")); b.IsNumber("""=SUMIF(D1:D120,">=5")""", 3 * R("sumif_k_ge5"));
        b.IsNear("=PERCENTILE(A1:A120,0.5)", R("median_x")); b.IsNumber("=LARGE(A1:A120,7)", R("large3_x")); b.IsNumber("=SMALL(A1:A120,13)", R("small5_x"));
        b.IsNumber("=COUNTBLANK(A1:E200)", 5 * 200 - 4 * 120);
        // The kept answer gives way when a cell changes.
        b.F("H1", "=SUM(A1:A120)").F("H2", """=COUNTIF(C1:C120,"A")""").F("H3", "=RANK(D7,D1:D120)").F("H4", """=SUMIF(C1:C120,"B",A1:A120)""");
        b.Calc();
        double before = b.V("H1").Number, sumB = b.V("H4").Number;
        bool firstIsA = Reference.G[0] == "A", firstIsB = Reference.G[0] == "B";
        b.Set("A1", Reference.X[0] + 1000).Set("C1", firstIsA ? "Z" : "A").Set("D7", 100);
        b.Calc();
        b.Near("H1", before + 1000);
        b.Number("H2", 3 * R("countif_g_A") + (firstIsA ? -1 : 1));
        b.Number("H3", 1);
        b.Near("H4", sumB - (firstIsB ? Reference.X[0] : 0));
    }

    static void Regression()
    {
        T.Covers("CORREL PEARSON RSQ SLOPE INTERCEPT COVARIANCE.P COVAR COVARIANCE.S STEYX FORECAST FORECAST.LINEAR SUMPRODUCT SUMXMY2 SUMX2MY2 SUMX2PY2");
        foreach (int times in new[] { 1, 3 })       // the second time over a range long enough to be kept
        {
            var b = Data(times);
            string x = $"A1:A{40 * times}", y = $"B1:B{40 * times}";
            b.IsNear($"=CORREL({x},{y})", R("correl")); b.IsNear($"=PEARSON({x},{y})", R("correl")); b.IsNear($"=RSQ({y},{x})", R("rsq"));
            b.IsNear($"=SLOPE({y},{x})", R("slope"), 1e-11); b.IsNear($"=INTERCEPT({y},{x})", R("intercept"), 1e-11);
            b.IsNear($"=COVARIANCE.P({x},{y})", R("covar_p"), 1e-11); b.IsNear($"=COVAR({x},{y})", R("covar_p"), 1e-11);
            b.IsNear($"=FORECAST(75,{y},{x})", R("forecast_75")); b.IsNear($"=FORECAST.LINEAR(75,{y},{x})", R("forecast_75"));
            b.IsNear($"=SUMPRODUCT({x},{y})", times * R("sumproduct")); b.IsNear($"=SUMXMY2({x},{y})", times * R("sumxmy2"));
            b.IsNear($"=SUMX2MY2({x},{y})", times * R("sumx2my2")); b.IsNear($"=SUMX2PY2({x},{y})", times * R("sumx2py2"));
            if (times > 1) continue;
            b.IsNear($"=COVARIANCE.S({x},{y})", R("covar_s"), 1e-11); b.IsNear($"=STEYX({y},{x})", R("steyx"), 1e-11);
            b.IsNear("=CORREL(A:A,B:B)", R("correl"));
            double above = 0;
            for (int i = 0; i < 40; i++) if (Reference.X[i] > 70) above += Reference.Y[i];
            b.IsNear("=SUMPRODUCT((A1:A40>70)*B1:B40)", above); b.IsNear("=SUMPRODUCT(--(A1:A40>70),B1:B40)", above);
            b.IsError("=SUMPRODUCT(A1:A40,B1:B39)", ErrorCode.Value); b.IsError("=CORREL(A1:A40,B1:B39)", ErrorCode.NA);
            b.IsError("=SLOPE(A1,B1)", ErrorCode.Div0);
        }
    }

    static void Criteria()
    {
        T.Covers("COUNTIF SUMIF AVERAGEIF COUNTIFS SUMIFS AVERAGEIFS MINIFS MAXIFS");
        var b = Data();
        b.IsNumber("""=COUNTIF(D1:D40,">3")""", R("countif_k_gt3")); b.IsNumber("=COUNTIF(D1:D40,4)", R("countif_k_eq4"));
        b.IsNumber("""=COUNTIF(D1:D40,"=4")""", R("countif_k_eq4")); b.IsNumber("""=COUNTIF(D1:D40,"<>2")""", R("countif_k_ne2"));
        b.IsNumber("""=COUNTIF(C1:C40,"A")""", R("countif_g_A")); b.IsNumber("""=COUNTIF(C1:C40,"a")""", R("countif_g_A"));
        b.IsNumber("""=COUNTIF(A1:A40,"<="&MEDIAN(A1:A40))""", R("countif_x_le_median"));
        b.IsNumber("""=COUNTIF(C1:C40,"?")""", 40); b.IsNumber("""=COUNTIF(A1:D40,"*")""", 40); b.IsNumber("""=COUNTIF(C1:C40,"<>A")""", 40 - R("countif_g_A"));
        b.IsNumber("""=COUNTIF(E1:E40,"")""", 40); b.IsNumber("""=COUNTIF(A1:A40,"<>")""", 40); b.IsNumber("""=COUNTIF(D1:D40,">"&D7)""", R("rank_desc_k7") - 1);
        // A test in order against an empty cell is ">" alone: it lets nothing pass.
        b.IsNumber("""=COUNTIF(D1:D40,">"&E7)""", 0); b.IsNumber("""=SUMIF(D1:D40,"<=")""", 0);
        b.IsNumber("""=COUNTIFS(D1:D40,">3",A1:A40,"<"&E7)""", 0); b.IsNumber("""=COUNTIF(E1:E40,"=")""", 40);
        b.IsNear("""=SUMIF(C1:C40,"B",A1:A40)""", R("sumif_g_B_x")); b.IsNear("""=AVERAGEIF(C1:C40,"C",B1:B40)""", R("averageif_g_C_y"));
        b.IsNumber("""=SUMIF(D1:D40,">=5")""", R("sumif_k_ge5")); b.IsNear("""=AVERAGEIF(D1:D40,"<3")""", R("averageif_k_lt3")); b.IsNear("=SUMIF(D1:D40,3,A1:A40)", R("sumif_k_eq3_x"));
        b.IsNear("""=SUMIF(C1:C40,"B",A1)""", R("sumif_g_B_x"));         // the sum range takes the shape of the test range
        b.IsError("""=AVERAGEIF(D1:D40,">99")""", ErrorCode.Div0);
        b.IsNumber("""=COUNTIFS(C1:C40,"A",D1:D40,">2")""", R("countifs_A_gt2"));
        b.IsNear("""=SUMIFS(A1:A40,C1:C40,"B",D1:D40,"<=4")""", R("sumifs_B_le4")); b.IsNear("""=AVERAGEIFS(B1:B40,C1:C40,"C",D1:D40,">1")""", R("averageifs_C_gt1"));
        b.IsNumber("""=MINIFS(A1:A40,C1:C40,"A")""", R("minifs_A")); b.IsNumber("""=MAXIFS(A1:A40,C1:C40,"A",D1:D40,">2")""", R("maxifs_A_gt2"));
        b.IsNumber("""=COUNTIFS(C:C,"A",D:D,">2")""", R("countifs_A_gt2")); b.IsNear("""=SUMIFS(A:A,C:C,"B",D:D,"<=4")""", R("sumifs_B_le4"));
        b.IsError("""=SUMIFS(A1:A40,C1:C39,"B")""", ErrorCode.Value);
    }

    static void Distributions()
    {
        T.Covers("NORM.S.DIST NORMSDIST NORM.DIST NORMDIST NORM.S.INV NORMSINV NORM.INV NORMINV T.DIST T.DIST.RT T.DIST.2T TDIST T.INV T.INV.2T TINV " +
                 "CHISQ.DIST CHISQ.DIST.RT CHIDIST CHISQ.INV CHISQ.INV.RT CHIINV F.DIST F.DIST.RT FDIST F.INV F.INV.RT FINV BINOM.DIST BINOMDIST " +
                 "POISSON.DIST POISSON EXPON.DIST EXPONDIST GAMMALN GAMMALN.PRECISE CONFIDENCE.NORM CONFIDENCE CONFIDENCE.T");
        var b = new Book();
        const double tight = 5e-14;
        b.IsNear("=NORM.S.DIST(1.3,TRUE)", R("pnorm_13"), tight); b.IsNear("=NORMSDIST(1.3)", R("pnorm_13"), tight); b.IsNear("=NORM.S.DIST(1.3,FALSE)", R("dnorm_13"), tight);
        b.IsNear("=NORM.DIST(82,70,12,TRUE)", R("pnorm_82"), tight); b.IsNear("=NORMDIST(82,70,12,FALSE)", R("dnorm_82"), tight);
        b.IsNear("=NORM.S.INV(0.975)", R("qnorm_975"), tight); b.IsNear("=NORMSINV(0.975)", R("qnorm_975"), tight);
        b.IsNear("=NORM.INV(0.2,70,12)", R("qnorm_02"), tight); b.IsNear("=NORMINV(0.2,70,12)", R("qnorm_02"), tight);
        b.IsNear("=NORM.S.DIST(-8,TRUE)", R("pnorm_m8"), 1e-12); b.IsNear("=NORM.S.INV(1E-10)", R("qnorm_1em10"), tight);
        b.IsNear("=T.DIST(2.1,9,TRUE)", R("pt_21_9"), tight); b.IsNear("=T.DIST(2.1,9,FALSE)", R("dt_21_9"), 1e-12);
        b.IsNear("=T.DIST.RT(2.1,9)", R("pt_21_9_rt"), tight); b.IsNear("=T.DIST.2T(2.1,9)", R("pt_21_9_2t"), tight);
        b.IsNear("=TDIST(2.1,9,1)", R("pt_21_9_rt"), tight); b.IsNear("=TDIST(2.1,9,2)", R("pt_21_9_2t"), tight);
        b.IsNear("=T.INV(0.975,9)", R("qt_975_9"), tight); b.IsNear("=T.INV.2T(0.05,9)", R("qt_2t_05_9"), tight); b.IsNear("=TINV(0.05,9)", R("qt_2t_05_9"), tight);
        b.IsNear("=T.DIST(-40,3,TRUE)", R("pt_m40_3"), 1e-12); b.IsNear("=T.INV(0.001,30)", R("qt_001_30"), tight);
        b.IsNear("=CHISQ.DIST(11.2,5,TRUE)", R("pchisq"), tight); b.IsNear("=CHISQ.DIST(11.2,5,FALSE)", R("dchisq"), 1e-12);
        b.IsNear("=CHISQ.DIST.RT(11.2,5)", R("pchisq_rt"), tight); b.IsNear("=CHIDIST(11.2,5)", R("pchisq_rt"), tight); b.IsNear("=CHISQ.DIST.RT(120,3)", R("pchisq_rt_far"), 1e-12);
        b.IsNear("=CHISQ.INV(0.95,5)", R("qchisq_95"), tight); b.IsNear("=CHISQ.INV.RT(0.05,5)", R("qchisq_rt_05"), tight); b.IsNear("=CHIINV(0.05,5)", R("qchisq_rt_05"), tight);
        b.IsNear("=F.DIST(3.4,4,20,TRUE)", R("pf"), tight); b.IsNear("=F.DIST(3.4,4,20,FALSE)", R("df"), 1e-12);
        b.IsNear("=F.DIST.RT(3.4,4,20)", R("pf_rt"), tight); b.IsNear("=FDIST(3.4,4,20)", R("pf_rt"), tight);
        b.IsNear("=F.INV(0.95,4,20)", R("qf_95"), tight); b.IsNear("=F.INV.RT(0.05,4,20)", R("qf_rt_05"), tight); b.IsNear("=FINV(0.05,4,20)", R("qf_rt_05"), tight);
        b.IsNear("=BINOM.DIST(7,20,0.3,TRUE)", R("pbinom"), tight); b.IsNear("=BINOM.DIST(7,20,0.3,FALSE)", R("dbinom"), tight); b.IsNear("=BINOMDIST(7,20,0.3,TRUE)", R("pbinom"), tight);
        b.IsNear("=BINOM.DIST(450,1000,0.47,FALSE)", R("dbinom_big"), 1e-12); b.IsNear("=BINOM.DIST(450,1000,0.47,TRUE)", R("pbinom_big"), 1e-12);
        b.IsNear("=POISSON.DIST(4,6.5,TRUE)", R("ppois"), tight); b.IsNear("=POISSON.DIST(4,6.5,FALSE)", R("dpois"), tight); b.IsNear("=POISSON(4,6.5,TRUE)", R("ppois"), tight);
        b.IsNear("=POISSON.DIST(950,1000,FALSE)", R("dpois_big"), 1e-11); b.IsNear("=POISSON.DIST(950,1000,TRUE)", R("ppois_big"), 1e-12);
        b.IsNear("=EXPON.DIST(1.7,0.8,TRUE)", R("pexp"), tight); b.IsNear("=EXPON.DIST(1.7,0.8,FALSE)", R("dexp"), tight); b.IsNear("=EXPONDIST(1.7,0.8,TRUE)", R("pexp"), tight);
        b.IsNear("=GAMMALN(7.3)", R("lgamma_73"), tight); b.IsNear("=GAMMALN.PRECISE(0.4)", R("lgamma_04"), tight); b.IsNear("=GAMMALN(150)", R("lgamma_150"), tight);
        b.IsNear("=CONFIDENCE.NORM(0.05,12,40)", R("confidence_norm"), tight); b.IsNear("=CONFIDENCE(0.05,12,40)", R("confidence_norm"), tight);
        b.IsNear("=CONFIDENCE.T(0.05,12,40)", R("confidence_t"), tight);
        // Outside the range each function has, Excel's answer is #NUM!.
        b.IsError("=NORM.S.INV(0)", ErrorCode.Num); b.IsError("=NORM.S.INV(1)", ErrorCode.Num); b.IsError("=NORM.DIST(1,0,0,TRUE)", ErrorCode.Num);
        b.IsError("=T.DIST(1,0,TRUE)", ErrorCode.Num); b.IsError("=T.DIST.2T(-1,5)", ErrorCode.Num); b.IsError("=CHISQ.DIST(-1,3,TRUE)", ErrorCode.Num);
        b.IsError("=F.INV(1.2,3,4)", ErrorCode.Num); b.IsError("=BINOM.DIST(5,4,0.5,TRUE)", ErrorCode.Num); b.IsError("=POISSON.DIST(-1,2,TRUE)", ErrorCode.Num);
        b.IsError("=GAMMALN(0)", ErrorCode.Num); b.IsError("""=NORM.S.DIST("a",TRUE)""", ErrorCode.Value);
    }

    static void Mathematics()
    {
        T.Covers("ABS SQRT EXP LN LOG LOG10 POWER MOD INT SIGN PI SIN COS TAN ASIN ACOS ATAN ATAN2 SINH COSH TANH DEGREES RADIANS SQRTPI FACT COMBIN PERMUT QUOTIENT GCD LCM");
        var b = new Book();
        const double tight = 4e-16;
        b.IsNear("=EXP(1.5)", R("exp_15"), tight); b.IsNear("=LN(7.3)", R("ln_73"), tight); b.IsNear("=LOG10(250)", R("log10_250"), tight);
        b.IsNear("=LOG(8,2)", R("log_8_2"), tight); b.IsNear("=LOG(250)", R("log10_250"), tight); b.IsNear("=SQRT(2)", R("sqrt_2"), tight);
        b.IsNear("=SIN(1)", R("sin_1"), tight); b.IsNear("=COS(1)", R("cos_1"), tight); b.IsNear("=TAN(1)", R("tan_1"), tight);
        b.IsNear("=ASIN(0.5)", R("asin_05"), tight); b.IsNear("=ACOS(0.5)", R("acos_05"), tight); b.IsNear("=ATAN(2)", R("atan_2"), tight);
        b.IsNear("=ATAN2(2,3)", R("atan2_2_3"), tight); b.IsNear("=SINH(1)", R("sinh_1"), tight); b.IsNear("=COSH(1)", R("cosh_1"), tight); b.IsNear("=TANH(1)", R("tanh_1"), tight);
        b.IsNear("=DEGREES(1)", R("degrees_1"), tight); b.IsNear("=RADIANS(90)", R("radians_90"), tight); b.IsNear("=SQRTPI(3)", R("sqrtpi_3"), tight);
        b.IsNear("=POWER(7.3,2.2)", R("power"), tight); b.IsNear("=7.3^2.2", R("power"), tight);
        b.IsNumber("=COMBIN(20,7)", R("choose_20_7")); b.IsNumber("=FACT(10)", R("factorial_10")); b.IsNumber("=FACT(0)", 1); b.IsNumber("=PI()", Math.PI);
        b.IsNumber("=ABS(-3.5)", 3.5); b.IsNumber("=SIGN(-3)", -1); b.IsNumber("=SIGN(0)", 0); b.IsNumber("=POWER(2,10)", 1024);
        b.IsNumber("=MOD(-3,2)", 1); b.IsNumber("=MOD(3,-2)", -1); b.IsNumber("=MOD(5.5,2)", 1.5); b.IsNumber("=INT(-3.2)", -4); b.IsNumber("=INT(3.9)", 3);
        b.IsNumber("=PERMUT(5,2)", 20); b.IsNumber("=QUOTIENT(7,2)", 3); b.IsNumber("=QUOTIENT(-7,2)", -3); b.IsNumber("=GCD(12,18)", 6); b.IsNumber("=LCM(4,6)", 12);
        b.IsNumber("=GCD(12,18,27)", 3); b.IsNumber("=COMBIN(5,0)", 1);
        // Large counts are multiplied out in twice the figures and rounded once, and a product that would pass beyond
        // the largest number on its way to an answer below it does not: 1029 choose 500 is 9.5E+307. A count that
        // no number can hold is #NUM! at once (the loops that stood here ran on without end).
        b.IsNumber("=COMBIN(149,50)", 1.341910727315462e40); b.IsNumber("=COMBIN(1029,500)", 9.509709389867502e307); b.IsNumber("=PERMUT(100,50)", 3.068518756254966e93);
        b.IsNumber("=PERMUT(170,170)", 7.257415615307999e306); b.IsError("=COMBIN(1E+15,5E+14)", ErrorCode.Num); b.IsError("=PERMUT(1E+15,1E+15)", ErrorCode.Num);
        b.IsNumber("=FACT(25)", 1.5511210043330986e25); b.IsNumber("=FACT(100)", 9.332621544394415e157); b.IsNumber("=FACT(170)", 7.257415615307999e306);
        b.IsError("=SQRT(-1)", ErrorCode.Num); b.IsError("=LN(0)", ErrorCode.Num); b.IsError("=MOD(1,0)", ErrorCode.Div0); b.IsError("=POWER(0,0)", ErrorCode.Num);
        b.IsError("=ACOS(2)", ErrorCode.Num); b.IsError("=FACT(-1)", ErrorCode.Num); b.IsError("=COMBIN(3,5)", ErrorCode.Num); b.IsError("=LOG(8,1)", ErrorCode.Div0);
        b.IsError("=EXP(1000)", ErrorCode.Num); b.IsError("""=ABS("a")""", ErrorCode.Value);
        // A function of one number answers for each cell of a range.
        b.Set("A1", 4).Set("A2", 9).Set("A3", 16);
        b.IsNumber("=SUM(SQRT(A1:A3))", 9);
    }

    static void Rounding()
    {
        T.Covers("ROUND ROUNDUP ROUNDDOWN TRUNC CEILING FLOOR CEILING.MATH FLOOR.MATH MROUND EVEN ODD");
        var b = new Book();
        // Excel rounds the number as its fifteen figures show it: 2.675 goes up, though the nearest double lies below it.
        b.IsNumber("=ROUND(2.675,2)", 2.68); b.IsNumber("=ROUND(1.005,2)", 1.01); b.IsNumber("=ROUND(-2.5,0)", -3); b.IsNumber("=ROUND(0.5,0)", 1);
        b.IsNumber("=ROUND(1234.5678,-2)", 1200); b.IsNumber("=ROUND(1250,-2)", 1300); b.IsNumber("=ROUND(2.5,0)", 3); b.IsNumber("=ROUND(1.23456789,4)", 1.2346);
        b.IsNumber("=ROUND(8.345,2)", 8.35); b.IsNumber("=ROUND(-1.455,2)", -1.46); b.IsNumber("=ROUND(123.456,0)", 123); b.IsNumber("=ROUND(0,2)", 0);
        b.IsNumber("=ROUNDUP(2.121,2)", 2.13); b.IsNumber("=ROUNDUP(-2.121,2)", -2.13); b.IsNumber("=ROUNDUP(2.1,0)", 3); b.IsNumber("=ROUNDUP(21,-1)", 30);
        b.IsNumber("=ROUNDDOWN(2.129,2)", 2.12); b.IsNumber("=ROUNDDOWN(-2.129,2)", -2.12); b.IsNumber("=ROUNDDOWN(29,-1)", 20);
        b.IsNumber("=TRUNC(-3.7)", -3); b.IsNumber("=TRUNC(3.789,2)", 3.78);
        b.IsNumber("=CEILING(2.1,1)", 3); b.IsNumber("=CEILING(-2.1,1)", -2); b.IsNumber("=CEILING(-2.1,-1)", -3); b.IsNear("=CEILING(2.5,0.2)", 2.6);
        b.IsNumber("=FLOOR(2.9,1)", 2); b.IsNumber("=FLOOR(-2.1,1)", -3); b.IsNear("=FLOOR(2.5,0.2)", 2.4);
        b.IsNumber("=CEILING.MATH(2.1)", 3); b.IsNumber("=CEILING.MATH(-2.1)", -2); b.IsNumber("=FLOOR.MATH(-2.1)", -3); b.IsNumber("=FLOOR.MATH(2.9)", 2);
        b.IsNumber("=MROUND(10,3)", 9); b.IsNumber("=MROUND(7.5,5)", 10); b.IsNumber("=EVEN(3)", 4); b.IsNumber("=EVEN(-3)", -4); b.IsNumber("=EVEN(2)", 2);
        b.IsNumber("=ODD(2)", 3); b.IsNumber("=ODD(0)", 1); b.IsNumber("=ODD(-2)", -3); b.IsNumber("=ODD(3)", 3);
        b.IsError("=CEILING(2.1,-1)", ErrorCode.Num); b.IsError("=MROUND(5,-2)", ErrorCode.Num); b.IsError("=FLOOR(2,0)", ErrorCode.Div0);
    }

    static void Logic()
    {
        T.Covers("IF IFS AND OR XOR NOT TRUE FALSE IFERROR IFNA SWITCH CHOOSE ISNUMBER ISTEXT ISNONTEXT ISLOGICAL ISBLANK ISERROR ISERR ISNA ISEVEN ISODD ISFORMULA NA N T TYPE ERROR.TYPE");
        var b = new Book();
        b.Set("A1", 1).Set("A2", 5).Set("A3", 9).F("B1", "=A1+1");
        b.IsText("""=IF(1>0,"y","n")""", "y"); b.IsText("""=IF(0,"y","n")""", "n"); b.IsLogical("""=IF(0,"y")""", false); b.IsNumber("=IF(TRUE,)", 0);
        b.IsError("""=IF("abc",1,2)""", ErrorCode.Value); b.IsError("=IF(1/0,1,2)", ErrorCode.Div0); b.IsNumber("=IF(FALSE,1/0,2)", 2);
        b.IsNumber("=SUM(IF(A1:A3>4,A1:A3,0))", 14); b.IsNumber("=SUM(IF(A1:A3>4,1))", 2);
        b.IsText("""=IFS(1>2,"a",2>1,"b")""", "b"); b.IsError("=IFS(FALSE,1)", ErrorCode.NA);
        b.IsLogical("=AND(TRUE,1,2>1)", true); b.IsLogical("=AND(TRUE,FALSE)", false); b.IsLogical("=OR(FALSE,0)", false); b.IsLogical("=OR(0,3)", true);
        b.IsLogical("=XOR(TRUE,TRUE,TRUE)", true); b.IsLogical("=XOR(TRUE,TRUE)", false); b.IsLogical("=NOT(0)", true); b.IsLogical("=NOT(TRUE)", false);
        b.IsError("""=AND("x")""", ErrorCode.Value); b.IsLogical("=AND(A1:A3>0)", true); b.IsLogical("=OR(A1:A3>9)", false); b.IsLogical("=TRUE()", true); b.IsLogical("=FALSE()", false);
        b.IsText("""=IFERROR(1/0,"e")""", "e"); b.IsNumber("""=IFERROR(5,"e")""", 5); b.IsNumber("=IFNA(NA(),3)", 3); b.IsError("=IFNA(1/0,3)", ErrorCode.Div0);
        b.IsText("""=SWITCH(2,1,"a",2,"b","z")""", "b"); b.IsText("""=SWITCH(9,1,"a","z")""", "z"); b.IsError("""=SWITCH(9,1,"a")""", ErrorCode.NA);
        b.IsText("""=CHOOSE(2,"a","b","c")""", "b"); b.IsError("""=CHOOSE(4,"a")""", ErrorCode.Value);
        b.IsLogical("=ISNUMBER(1)", true); b.IsLogical("""=ISNUMBER("1")""", false); b.IsLogical("""=ISTEXT("a")""", true); b.IsLogical("=ISNONTEXT(1)", true);
        b.IsLogical("=ISLOGICAL(TRUE)", true); b.IsLogical("=ISBLANK(E1)", true); b.IsLogical("""=ISBLANK("")""", false); b.IsLogical("=ISBLANK(A1)", false);
        b.IsLogical("=ISERROR(1/0)", true); b.IsLogical("=ISERROR(1)", false); b.IsLogical("=ISERR(NA())", false); b.IsLogical("=ISERR(1/0)", true); b.IsLogical("=ISNA(NA())", true);
        b.IsLogical("=ISEVEN(4)", true); b.IsLogical("=ISODD(4)", false); b.IsLogical("=ISODD(-3)", true); b.IsLogical("=ISFORMULA(B1)", true); b.IsLogical("=ISFORMULA(A1)", false);
        b.IsError("=NA()", ErrorCode.NA); b.IsNumber("""=N("a")""", 0); b.IsNumber("=N(TRUE)", 1); b.IsNumber("=N(5)", 5);
        b.IsText("""=T("a")""", "a"); b.IsText("=T(5)", "");
        b.IsNumber("=TYPE(1)", 1); b.IsNumber("""=TYPE("a")""", 2); b.IsNumber("=TYPE(TRUE)", 4); b.IsNumber("=TYPE(1/0)", 16); b.IsNumber("=TYPE(A1:A3)", 64);
        b.IsNumber("=ERROR.TYPE(1/0)", 2); b.IsNumber("=ERROR.TYPE(NA())", 7); b.IsError("=ERROR.TYPE(1)", ErrorCode.NA);
        b.IsNumber("=SUM(--ISNUMBER(A1:A4))", 3);
    }

    static Book Table()
    {
        var b = new Book();
        string[] names = ["ten", "twenty", "thirty", "forty", "fifty"];
        for (int i = 0; i < 5; i++)
        {
            b.S.SetNumber(i, 0, (i + 1) * 10); b.S.SetText(i, 1, names[i]); b.S.SetNumber(i, 2, i + 1.5);
            b.S.SetNumber(0, 4 + i, (i + 1) * 10); b.S.SetNumber(1, 4 + i, i + 1.5);      // the same table on its side, in E1:I2
            b.S.SetNumber(i, 10, (5 - i) * 10);                                             // K: 50 down to 10
        }
        b.Set("L1", 1).Set("L2", 2).Set("L3", 1).Set("L4", 2).Set("M1", "a").Set("M2", "b").Set("M3", "c").Set("M4", "d");
        return b;
    }

    static void Lookups()
    {
        T.Covers("VLOOKUP HLOOKUP INDEX MATCH XLOOKUP LOOKUP ROW COLUMN ROWS COLUMNS OFFSET INDIRECT");
        var b = Table();
        b.IsText("=VLOOKUP(30,A1:C5,2,FALSE)", "thirty"); b.IsNumber("=VLOOKUP(35,A1:C5,3)", 3.5); b.IsNumber("=VLOOKUP(35,A1:C5,3,TRUE)", 3.5);
        b.IsError("=VLOOKUP(5,A1:C5,2)", ErrorCode.NA); b.IsError("=VLOOKUP(35,A1:C5,2,FALSE)", ErrorCode.NA); b.IsError("=VLOOKUP(30,A1:C5,4,FALSE)", ErrorCode.Ref);
        b.IsNumber("""=VLOOKUP("TWENTY",B1:C5,2,FALSE)""", 2.5); b.IsNumber("""=VLOOKUP("fo*",B1:C5,2,FALSE)""", 4.5); b.IsNumber("=VLOOKUP(99,A:C,3)", 5.5);
        b.IsNumber("=HLOOKUP(40,E1:I2,2,FALSE)", 4.5); b.IsNumber("=HLOOKUP(45,E1:I2,2)", 4.5); b.IsError("=HLOOKUP(5,E1:I2,2)", ErrorCode.NA);
        b.IsNumber("=MATCH(30,A1:A5,0)", 3); b.IsNumber("=MATCH(35,A1:A5,1)", 3); b.IsNumber("=MATCH(35,A1:A5)", 3); b.IsError("=MATCH(5,A1:A5,1)", ErrorCode.NA);
        b.IsNumber("=MATCH(35,K1:K5,-1)", 2); b.IsNumber("""=MATCH("thirty",B1:B5,0)""", 3); b.IsNumber("""=MATCH("t*",B1:B5,0)""", 1); b.IsNumber("=MATCH(40,E1:I1,0)", 4);
        b.IsError("=MATCH(35,A1:A5,0)", ErrorCode.NA);
        b.IsNumber("=INDEX(A1:C5,2,3)", 2.5); b.IsNumber("=INDEX(A1:A5,4)", 40); b.IsText("=INDEX(A1:C1,2)", "ten"); b.IsError("=INDEX(A1:C5,6,1)", ErrorCode.Ref);
        b.IsNumber("=SUM(INDEX(A1:C5,0,3))", 17.5); b.IsNumber("=SUM(INDEX(A1:C5,2,0))", 22.5); b.IsNumber("=INDEX(C1:C5,MATCH(40,A1:A5,0))", 4.5);
        b.IsNumber("=INDEX({1,2;3,4},2,1)", 3);
        b.IsNumber("=INDEX(A1:C5,2,3,1)", 2.5); b.IsError("=INDEX(A1:C5,2,3,2)", ErrorCode.Ref); b.IsError("=INDEX(A1:C5,2,3,0)", ErrorCode.Value);
        b.IsNumber("=XLOOKUP(30,A1:A5,C1:C5)", 3.5); b.IsError("=XLOOKUP(35,A1:A5,C1:C5)", ErrorCode.NA); b.IsText("""=XLOOKUP(35,A1:A5,C1:C5,"none")""", "none");
        b.IsNumber("=XLOOKUP(35,A1:A5,C1:C5,,-1)", 3.5); b.IsNumber("=XLOOKUP(35,A1:A5,C1:C5,,1)", 4.5); b.IsNumber("""=XLOOKUP("f*",B1:B5,A1:A5,,2)""", 40);
        b.IsText("=XLOOKUP(1,L1:L4,M1:M4)", "a"); b.IsText("=XLOOKUP(1,L1:L4,M1:M4,,0,-1)", "c"); b.IsNumber("=XLOOKUP(40,E1:I1,E2:I2)", 4.5);
        b.IsText("=LOOKUP(35,A1:A5,B1:B5)", "thirty"); b.IsNumber("=LOOKUP(35,A1:A5)", 30); b.IsError("=LOOKUP(5,A1:A5)", ErrorCode.NA);
        b.IsNumber("=ROW(A5)", 5); b.IsNumber("=COLUMN(C1)", 3); b.IsNumber("=ROWS(A1:C5)", 5); b.IsNumber("=COLUMNS(A1:C5)", 3); b.IsNumber("=SUM(ROW(A1:A3))", 6);
        b.F("P7", "=ROW()+COLUMN()");
        b.Calc();
        b.Number("P7", 7 + 16);
        b.IsText("=OFFSET(A1,2,1)", "thirty"); b.IsNumber("=SUM(OFFSET(A1,0,0,5,1))", 150); b.IsNumber("=SUM(OFFSET(A1,1,2,2,1))", 6); b.IsError("=OFFSET(A1,-1,0)", ErrorCode.Ref);
        b.IsNumber("""=INDIRECT("A"&2)""", 20); b.IsNumber("""=SUM(INDIRECT("A1:A5"))""", 150); b.IsNumber("""=INDIRECT("Sheet1!C3")""", 3.5); b.IsError("""=INDIRECT("not a cell")""", ErrorCode.Ref);

        // What a lookup reads through OFFSET or INDIRECT is found again after a change, though no formula names the cell.
        b.F("Q1", "=SUM(OFFSET(A1,0,0,5,1))").F("Q2", """=INDIRECT("C"&3)""");
        b.Calc();
        b.Set("A3", 31).Set("C3", 8);
        b.Calc();
        b.Number("Q1", 151); b.Number("Q2", 8);
    }

    static void LongLookups()
    {
        T.Covers("VLOOKUP MATCH XLOOKUP INDEX");
        var b = new Book();
        const int rows = 500;
        for (int r = 0; r < rows; r++)
        {
            int key = (r * 7919) % rows;        // every key from 0 to 499 once, out of order
            b.S.SetNumber(r, 0, key);
            b.S.SetText(r, 1, "name" + key);
            b.S.SetNumber(r, 2, key * 1.5);
        }
        b.Set("A501", 123);                     // a second 123, further down: the first one is the answer
        b.Set("C501", -1);
        for (int key = 0; key < rows; key += 61)
        {
            int at = -1;
            for (int r = 0; r < rows; r++) if ((r * 7919) % rows == key) { at = r; break; }
            b.IsNumber($"=MATCH({key},A1:A501,0)", at + 1);
            b.IsNumber($"=VLOOKUP({key},A1:C501,3,FALSE)", key * 1.5);
            b.IsNumber($"=XLOOKUP({key},A:A,C:C)", key * 1.5);
            b.IsNumber($"""=MATCH("NAME{key}",B1:B501,0)""", at + 1);
            b.IsText($"=INDEX(B:B,MATCH({key},A:A,0))", "name" + key);
        }
        b.IsNumber("=VLOOKUP(123,A1:C501,3,FALSE)", 123 * 1.5);
        b.IsNumber("=XLOOKUP(123,A1:A501,C1:C501,,0,-1)", -1);
        b.IsError("=MATCH(1000,A1:A501,0)", ErrorCode.NA);
        b.F("F1", "=VLOOKUP(77,A1:C501,3,FALSE)");
        b.Calc();
        b.Number("F1", 115.5);
        int row77 = -1;
        for (int r = 0; r < rows; r++) if ((r * 7919) % rows == 77) row77 = r;
        b.S.SetNumber(row77, 2, 5);
        b.Calc();
        b.Number("F1", 5);
        b.S.SetNumber(row77, 0, -77);
        b.Calc();
        b.Error("F1", ErrorCode.NA, "the kept index gives way when a key changes");
    }

    static void Arrays()
    {
        T.Covers("SEQUENCE FILTER SORT UNIQUE TRANSPOSE");
        var b = new Book();
        double[] values = [5, 3, 9, 3, 7, 1];
        string[] labels = ["e", "c", "i", "c", "g", "a"];
        for (int i = 0; i < 6; i++) { b.S.SetNumber(i, 0, values[i]); b.S.SetText(i, 1, labels[i]); }
        b.F("D1", "=SEQUENCE(2,3,10,5)").F("D4", "=SEQUENCE(3)").F("H1", "=FILTER(A1:B6,A1:A6>4)").F("K1", "=SORT(A1:A6)").F("L1", "=SORT(A1:B6,1,-1)");
        b.F("N1", "=UNIQUE(A1:A6)").F("O1", "=UNIQUE(A1:A6,,TRUE)").F("P1", "=TRANSPOSE(A1:B2)").F("R1", "=SORT(B1:B6)").F("S1", "=SORT(A1:B6,2)");
        b.Calc();
        b.Number("D1", 10); b.Number("E1", 15); b.Number("F1", 20); b.Number("D2", 25); b.Number("F2", 35); b.Number("D6", 3);
        b.Number("H1", 5); b.Text("I1", "e"); b.Number("H2", 9); b.Text("I2", "i"); b.Number("H3", 7); b.Text("I3", "g"); b.Empty("H4");
        b.Number("K1", 1); b.Number("K2", 3); b.Number("K3", 3); b.Number("K6", 9); b.Empty("K7");
        b.Number("L1", 9); b.Text("M1", "i"); b.Number("L6", 1); b.Text("M6", "a"); b.Number("L4", 3); b.Text("M4", "c");
        b.Number("N1", 5); b.Number("N2", 3); b.Number("N3", 9); b.Number("N4", 7); b.Number("N5", 1); b.Empty("N6");
        b.Number("O1", 5); b.Number("O2", 9); b.Number("O3", 7); b.Number("O4", 1); b.Empty("O5");
        b.Number("P1", 5); b.Number("Q1", 3); b.Text("P2", "e"); b.Text("Q2", "c");
        b.Text("R1", "a"); b.Text("R6", "i"); b.Number("S1", 1); b.Text("T1", "a"); b.Number("S2", 3); b.Number("S6", 9);
        b.IsNumber("=SUM(FILTER(A1:A6,B1:B6=\"c\"))", 6); b.IsNumber("=COUNT(UNIQUE(A1:A6))", 5); b.IsNumber("=SUM(SEQUENCE(100))", 5050);
        b.IsError("=FILTER(A1:A6,A1:A6>100)", ErrorCode.Calc); b.IsText("""=FILTER(A1:A6,A1:A6>100,"none")""", "none");
        b.IsNumber("=INDEX(SORT(A1:A6,1,-1),2)", 7); b.IsNumber("=SUM(TRANSPOSE(A1:A6)*{1,1,1,1,1,1})", 28);
        b.IsError("=SEQUENCE(0)", ErrorCode.Calc); b.IsError("=SEQUENCE(-1)", ErrorCode.Value); b.IsError("=FILTER(A1:A6,A1:A5>1)", ErrorCode.Value);
        // The arrays follow their inputs.
        b.Set("A2", 30);
        b.Calc();
        b.Number("H2", 30); b.Text("I2", "c"); b.Number("H4", 7); b.Number("K6", 30); b.Number("N2", 30); b.Number("N3", 9); b.Number("N4", 3); b.Number("O2", 30); b.Number("O5", 7);
    }

    /// <summary>The older functions see no text of more than 255 characters (Value.MostRead; Excel's own answers, 29 December 2026).</summary>
    static void LongTexts()
    {
        var b = new Book();
        string just = new('b', 255), over = new('b', 256);
        b.Set("A1", "a").Set("A2", just).Set("A3", over).Set("A4", "c").Set("B1", 1).Set("B2", 2).Set("B3", 3).Set("B4", 4);
        b.Set("D1", over).Set("D2", just).Set("E1", new string('0', 250) + "101").Set("E2", new string('0', 253) + "17");
        // As the text to look for: refused by MATCH and its kin, and by the tests of COUNTIF and its kin.
        foreach (string f in (string[])["MATCH(D1,A1:A4,0)", "MATCH(D1,A1:A4,1)", "MATCH(D1,A1:A4,-1)", "VLOOKUP(D1,A1:B4,2,FALSE)", "VLOOKUP(D1,A1:B4,2)", "HLOOKUP(D1,A1:B4,2,FALSE)", "LOOKUP(D1,A1:A4,B1:B4)",
            "COUNTIF(A1:A4,D1)", "SUMIF(A1:A4,D1,B1:B4)", "AVERAGEIF(A1:A4,D1,B1:B4)", "COUNTIFS(A1:A4,D1)", "SUMIFS(B1:B4,A1:A4,D1)", "MAXIFS(B1:B4,A1:A4,D1)", "COUNTIF(A1:A4,\"=\"&D2)", "SEARCH(D1,D1)"])
            b.IsError("=" + f, ErrorCode.Value);
        b.IsNumber("=MATCH(D2,A1:A4,0)", 2); b.IsNumber("=VLOOKUP(D2,A1:B4,2,FALSE)", 2); b.IsNumber("=COUNTIF(A1:A4,D2)", 1); b.IsNumber("=SUMIF(A1:A4,D2,B1:B4)", 2); b.IsNumber("=SEARCH(D2,D1)", 1);
        // Among the values gone through: passed over by MATCH, seen by COUNTIF.
        b.IsError("=MATCH(\"b*\",A3:A4,0)", ErrorCode.NA); b.IsNumber("=MATCH(\"bz\",A1:A4,1)", 2); b.IsNumber("=COUNTIF(A1:A4,\"b*\")", 2); b.IsNumber("=SUMIF(A1:A4,\"b*\",B1:B4)", 5);
        // XLOOKUP, XMATCH, FIND and = have no such limit.
        b.IsNumber("=XMATCH(D1,A1:A4)", 3); b.IsNumber("=XLOOKUP(D1,A1:A4,B1:B4)", 3); b.IsNumber("=FIND(D1,D1)", 1); b.IsNumber("=SUMPRODUCT((A1:A4=D1)*B1:B4)", 3);
        // As a number: 255 characters are read, 256 are not.
        b.IsNumber("=E2+0", 17); b.IsNumber("=SUMPRODUCT(--E2)", 17);
        // (E1 has 253 characters: read.)
        b.IsNumber("=E1+0", 101); b.IsError("=(\"000\"&E1)+0", ErrorCode.Value); b.IsNumber("=SUM(E1,1)", 1);
        // Beyond the largest number that can be typed, and too near to nothing.
        foreach (string s in (string[])["1E308", "-1E308", "12345E304", "1E309", "1E-310", "1E-400", "0E-309", "0E309"]) b.IsError($"=\"{s}\"+0", ErrorCode.Value);
        b.IsNumber("=\"9.99999999999999E307\"+0", 9.99999999999999e307); b.IsNumber("=\"1E-309\"+0", 0); b.IsNumber("=\"0E308\"+0", 0); b.IsNumber("=\"0\"+0", 0);
        // N and T.
        b.IsError("=N(D1&\"\")", ErrorCode.Value); b.IsError("=T(D1&\"\")", ErrorCode.Value); b.IsText("=T(D1)", ""); b.IsText("=T(D2)", just); b.IsNumber("=N(D1)", 0);
        b.IsNumber("=TYPE(D1)", 64); b.IsNumber("=TYPE(D2)", 2);
    }

    /// <summary>
    /// LEFT and RIGHT take an emoji for one character in every version of Excel. LEN, MID, REPLACE, FIND and SEARCH do so
    /// since Compatibility Version 2, and count two before: here they count one, for viewing only.
    /// </summary>
    static void Pairs()
    {
        var b = new Book();
        b.Set("A1", "a\U0001F600b").Set("A2", "ab");
        foreach (var (f, answer) in ((string, object)[])[("LEN(A1)", 3.0), ("MID(A1,2,1)", "\U0001F600"), ("MID(A1,3,1)", "b"), ("FIND(\"b\",A1)", 3.0), ("SEARCH(\"B\",A1)", 3.0), ("REPLACE(A1,2,1,\"x\")", "axb"), ("REPLACE(A1,3,0,\"x\")", "a\U0001F600xb")])
        {
            b.F("C1", "=" + f);
            b.Calc();
            if (answer is double n) b.Number("C1", n, f); else b.Text("C1", (string)answer, f);
            T.True(!b.Usable("C1"), f + " is for viewing only: older versions of Excel count otherwise");
        }
        foreach (var (f, answer) in ((string, object)[])[("LEFT(A1,2)", "a\U0001F600"), ("RIGHT(A1,2)", "\U0001F600b"), ("RIGHT(A1,3)", "a\U0001F600b"), ("LEFT(A1,1)", "a"), ("LEN(A2)", 2.0), ("MID(A2,2,1)", "b"), ("FIND(\"b\",A2)", 2.0), ("SUBSTITUTE(A1,\"b\",\"c\")", "a\U0001F600c"), ("UNICODE(MID(A2,1,1))", 97.0)])
        {
            b.F("C1", "=" + f);
            b.Calc();
            if (answer is double n) b.Number("C1", n, f); else b.Text("C1", (string)answer, f);
            T.True(b.Usable("C1"), f + " is the same in every version");
        }
        // A text cut off at the most there may be is not cut in the middle of a pair.
        b.F("C1", "=RIGHT(REPT(\"a\",32766)&A1&\"x\",1)");
        b.F("C2", "=RIGHT(CONCATENATE(REPT(\"a\",32766),REPLACE(A1,1,1,\"\")),1)");
        b.Calc();
        b.Text("C1", "a", "& leaves out half of a pair"); b.Text("C2", "a", "and so does CONCATENATE");
    }

    static void TextFunctions()
    {
        T.Covers("LEN LEFT RIGHT MID UPPER LOWER PROPER TRIM CONCATENATE CONCAT TEXTJOIN SUBSTITUTE REPLACE FIND SEARCH REPT EXACT UNICHAR UNICODE");
        var b = new Book();
        b.Set("A1", "x").Set("B1", 2).Set("A2", "y").Set("B2", true);
        b.IsNumber("""=LEN("hello")""", 5); b.IsNumber("=LEN(12345)", 5); b.IsNumber("=LEN(1/3)", 17); b.IsNumber("=LEN(E1)", 0);
        b.IsText("""=LEFT("hello",2)""", "he"); b.IsText("""=LEFT("hello")""", "h"); b.IsText("""=LEFT("hi",9)""", "hi"); b.IsText("""=RIGHT("hello",3)""", "llo"); b.IsText("""=RIGHT("hello")""", "o");
        b.IsText("""=MID("hello",2,3)""", "ell"); b.IsText("""=MID("hello",9,2)""", ""); b.IsText("""=MID("hello",4,99)""", "lo"); b.IsError("""=MID("hello",0,1)""", ErrorCode.Value);
        b.IsText("""=UPPER("Abc")""", "ABC"); b.IsText("""=LOWER("AbC")""", "abc"); b.IsText("""=PROPER("hello wORLD-foo")""", "Hello World-Foo"); b.IsText("""=TRIM("  a   b  ")""", "a b");
        b.IsText("""=CONCATENATE("a",1,TRUE)""", "a1TRUE"); b.IsText("=CONCAT(A1:B2)", "x2yTRUE"); b.IsText("""=CONCAT("a",A1:A2,3)""", "axy3");
        b.IsText("""=TEXTJOIN("-",TRUE,"a","","b")""", "a-b"); b.IsText("""=TEXTJOIN("-",FALSE,"a","","b")""", "a--b"); b.IsText("""=TEXTJOIN(", ",TRUE,A1:A3)""", "x, y");
        b.IsText("""=SUBSTITUTE("a-b-c","-","+")""", "a+b+c"); b.IsText("""=SUBSTITUTE("a-b-c","-","+",2)""", "a-b+c"); b.IsText("""=SUBSTITUTE("abc","B","x")""", "abc");
        b.IsText("""=REPLACE("abcdef",2,3,"XY")""", "aXYef"); b.IsText("""=REPLACE("abc",9,1,"Z")""", "abcZ");
        b.IsNumber("""=FIND("c","abcabc")""", 3); b.IsNumber("""=FIND("c","abcabc",4)""", 6); b.IsError("""=FIND("C","abc")""", ErrorCode.Value);
        b.IsNumber("""=SEARCH("C","abc")""", 3); b.IsNumber("""=SEARCH("b?d","abcd")""", 2); b.IsNumber("""=SEARCH("a*d","xxabcd")""", 3); b.IsError("""=SEARCH("z","abc")""", ErrorCode.Value);
        b.IsText("""=REPT("ab",3)""", "ababab"); b.IsText("""=REPT("ab",0)""", ""); b.IsLogical("""=EXACT("a","A")""", false); b.IsLogical("""=EXACT("a","a")""", true);
        b.IsText("=UNICHAR(960)", "π"); b.IsNumber("""=UNICODE("π")""", 960);
        b.IsNumber("=SUM(LEN(A1:A2))", 2); b.IsError("=LEN(1/0)", ErrorCode.Div0);
    }

    static void Dates()
    {
        T.Covers("DATE YEAR MONTH DAY WEEKDAY DATEDIF");
        var b = new Book();
        b.IsNumber("=DATE(2024,2,29)", 45351); b.IsNumber("=DATE(1900,1,1)", 1); b.IsNumber("=DATE(1900,2,28)", 59); b.IsNumber("=DATE(1900,3,1)", 61);
        b.IsNumber("=DATE(2000,1,1)", 36526); b.IsNumber("=DATE(2024,14,1)", 45689); b.IsNumber("=DATE(2024,1,0)", 45291); b.IsNumber("=DATE(99,1,1)", 36161);
        b.IsNumber("=DATE(2024,3,-1)", 45350); b.IsError("=DATE(10000,1,1)", ErrorCode.Num); b.IsError("=DATE(1900,1,-5)", ErrorCode.Num);
        b.IsNumber("=YEAR(45351)", 2024); b.IsNumber("=MONTH(45351)", 2); b.IsNumber("=DAY(45351)", 29); b.IsNumber("=YEAR(36526)", 2000);
        // Excel's calendar has a 29 February 1900; day 61 is 1 March.
        b.IsNumber("=MONTH(60)", 2); b.IsNumber("=DAY(60)", 29); b.IsNumber("=MONTH(61)", 3); b.IsNumber("=DAY(61)", 1); b.IsNumber("=DAY(59)", 28); b.IsNumber("=DAY(1)", 1);
        b.IsNumber("=YEAR(45351.75)", 2024); b.IsError("=YEAR(-1)", ErrorCode.Num);
        b.IsNumber("=WEEKDAY(45351)", 5); b.IsNumber("=WEEKDAY(45351,2)", 4); b.IsNumber("=WEEKDAY(45351,3)", 3); b.IsNumber("=WEEKDAY(1)", 1); b.IsNumber("=WEEKDAY(45353)", 7);
        b.IsNumber("=WEEKDAY(45354,2)", 7); b.IsNumber("=WEEKDAY(45351,11)", 4); b.IsNumber("=WEEKDAY(45351,16)", 6);
        b.IsNumber("=DATE(2025,1,1)-DATE(2024,1,1)", 366);
        // Whole years and months between two dates: an age.
        b.IsNumber("""=DATEDIF(DATE(1950,1,10),DATE(2026,12,1),"Y")""", 76); b.IsNumber("""=DATEDIF(DATE(1950,12,2),DATE(2026,12,1),"Y")""", 75);
        b.IsNumber("""=DATEDIF(DATE(1950,12,1),DATE(2026,12,1),"Y")""", 76); b.IsNumber("""=DATEDIF(DATE(2000,2,29),DATE(2001,2,28),"Y")""", 0);
        b.IsNumber("""=DATEDIF(DATE(2000,2,29),DATE(2001,3,1),"Y")""", 1); b.IsNumber("""=DATEDIF(DATE(2020,1,31),DATE(2020,2,29),"M")""", 0);
        b.IsNumber("""=DATEDIF(DATE(2020,1,31),DATE(2020,3,31),"M")""", 2); b.IsNumber("""=DATEDIF(DATE(2019,11,15),DATE(2021,2,14),"M")""", 14);
        b.IsNumber("""=DATEDIF(DATE(2019,11,15),DATE(2021,2,14),"YM")""", 2); b.IsNumber("""=DATEDIF(DATE(2019,11,15),DATE(2021,2,15),"ym")""", 3);
        b.IsNumber("""=DATEDIF(DATE(2024,1,1),DATE(2025,1,1),"D")""", 366); b.IsNumber("""=DATEDIF(45351,45351,"D")""", 0);
        b.IsError("""=DATEDIF(DATE(2025,1,1),DATE(2024,1,1),"Y")""", ErrorCode.Num); b.IsError("""=DATEDIF(1,2,"W")""", ErrorCode.Num);
        b.IsNumber("""=DATEDIF(DATE(2020,1,31),DATE(2020,3,1),"MD")""", -1);
    }

    /// <summary>Dates against .NET's own calendar, from March 1900 on, where Excel's calendar is the real one; times against whole seconds.</summary>
    static void Moments()
    {
        T.Covers("DAYS EDATE EOMONTH HOUR MINUTE SECOND TIME");
        var b = new Book();
        var random = new Random(20261229);
        var zero = new DateTime(1899, 12, 30);
        const int cases = 4000;
        var wanted = new (double Later, double End, double Days)[cases];
        for (int i = 0; i < cases; i++)
        {
            DateTime day = zero.AddDays(random.Next(61, 2958466)), other = zero.AddDays(random.Next(61, 2958466)), later;
            int months;
            do months = random.Next(-1500, 1501);
            while ((day.Year + months / 12) is < 1902 or > 9997);
            later = day.AddMonths(months);
            double serial = (day - zero).TotalDays;
            wanted[i] = ((later - zero).TotalDays, (new DateTime(later.Year, later.Month, DateTime.DaysInMonth(later.Year, later.Month)) - zero).TotalDays, (other - day).TotalDays);
            int row = i + 1;
            // A part of a day, and a part of a month, change nothing.
            b.Set($"A{row}", serial + (i % 3 == 0 ? random.NextDouble() * 0.999 : 0)).Set($"B{row}", months + (i % 5 == 0 ? 0.4 * Math.Sign(months) : 0)).Set($"C{row}", (other - zero).TotalDays);
            b.F($"D{row}", $"=EDATE(A{row},B{row})").F($"E{row}", $"=EOMONTH(A{row},B{row})").F($"F{row}", $"=DAYS(C{row},A{row})");
        }
        b.Calc();
        for (int i = 0; i < cases; i++)
        {
            int row = i + 1;
            T.True(b.V($"D{row}").Number == wanted[i].Later && b.V($"E{row}").Number == wanted[i].End && b.V($"F{row}").Number == wanted[i].Days,
                $"{b.V($"A{row}")} and {b.V($"B{row}")} months: {Book.Show(b.V($"D{row}"))}, {Book.Show(b.V($"E{row}"))}, {Book.Show(b.V($"F{row}"))}");
            T.True(b.Usable($"D{row}") && b.Usable($"E{row}") && b.Usable($"F{row}"), $"row {row}: for use");
        }
        // The end of a shorter month, and the leap days.
        b.IsNumber("=EDATE(DATE(2024,1,31),1)-DATE(2024,2,29)", 0); b.IsNumber("=EDATE(DATE(2023,1,31),1)-DATE(2023,2,28)", 0); b.IsNumber("=EOMONTH(DATE(2100,2,1),0)-DATE(2100,2,28)", 0);
        b.IsNumber("=EDATE(45322,1)", 45351); b.IsNumber("=EOMONTH(45306,1)", 45351); b.IsNumber("=DAYS(45351,45292)", 59);

        // Every second of a day, by itself and as part of a date.
        b = new Book();
        var seconds = new List<(int Second, int Row)>();
        for (int s = 0, row = 1; s < 86400; s += 7, row++)
        {
            b.Set($"A{row}", (s % 2 == 0 ? 45000 : 0) + s / 86400.0);
            b.F($"B{row}", $"=HOUR(A{row})").F($"C{row}", $"=MINUTE(A{row})").F($"D{row}", $"=SECOND(A{row})").F($"E{row}", $"=TIME({s / 3600},{s / 60 % 60},{s % 60})");
            seconds.Add((s, row));
        }
        b.Calc();
        foreach (var (s, row) in seconds)
            T.True(b.V($"B{row}").Number == s / 3600 && b.V($"C{row}").Number == s / 60 % 60 && b.V($"D{row}").Number == s % 60 && b.V($"E{row}").Number == s / 86400.0,
                $"second {s} of the day: {Book.Show(b.V($"B{row}"))}, {Book.Show(b.V($"C{row}"))}, {Book.Show(b.V($"D{row}"))}, TIME {Book.Show(b.V($"E{row}"))}");
        // Rounded to the second, the day too: 0.4 seconds before midnight is midnight.
        b.IsNumber("=HOUR(45000.999995)", 0); b.IsNumber("=MINUTE(45000.999995)", 0); b.IsNumber("=SECOND(45000.999995)", 0); b.IsNumber("=DAY(45000.999995)-DAY(45001)", 0);
        b.IsNumber("=HOUR(45000.99999)", 23); b.IsNumber("=SECOND(45000.99999)", 59);
        b.IsNear("=TIME(12,30,0)", 12.5 / 24); b.IsNumber("=TIME(27,0,0)", 0.125); b.IsNumber("=TIME(0,-30,3600)", 1 / 48.0); b.IsNumber("=HOUR(0.75)", 18);
        b.IsError("=TIME(0,-1,0)", ErrorCode.Num); b.IsError("=TIME(-0.5,0,0)", ErrorCode.Num); b.IsError("=TIME(32768,0,0)", ErrorCode.Num); b.IsError("=HOUR(-1)", ErrorCode.Num);
        b.IsError("=EDATE(1,-1)", ErrorCode.Num); b.IsError("=EOMONTH(2958465,1)", ErrorCode.Num); b.IsError("=DAYS(-1,1)", ErrorCode.Num); b.IsError("""=EDATE("x",1)""", ErrorCode.Value);
        b.IsError("""=HOUR("12:30")""", ErrorCode.Unsupported); b.IsNumber("""=DAYS("2024-03-01",1)""", 45351);
    }

    /// <summary>
    /// Everyday functions, held to what was worked out apart from the engine: R for the hyperbolic functions, the
    /// calendar counted by hand, and the examples of Excel's own documentation.
    /// </summary>
    static void MoreMathematics()
    {
        T.Covers("ACOSH ASINH ATANH ACOT ACOTH COT CSC SEC COTH CSCH SECH CEILING.MATH FLOOR.MATH CEILING.PRECISE ISO.CEILING FLOOR.PRECISE ECMA.CEILING " +
            "BITAND BITOR BITXOR BITLSHIFT BITRSHIFT DELTA GESTEP BASE DECIMAL ROMAN ARABIC PERCENTOF");
        var b = new Book();
        const double tight = 1e-15;
        b.IsNear("=ACOSH(2.5)", R("acosh_25"), tight); b.IsNear("=ASINH(-3.2)", R("asinh_m32"), tight); b.IsNear("=ATANH(0.35)", R("atanh_035"), tight);
        b.IsNear("=ACOT(2)", R("acot_2"), tight); b.IsNear("=ACOT(-2)", R("acot_m2"), tight); b.IsNear("=ACOTH(3)", R("acoth_3"), tight);
        b.IsNear("=COT(1.2)", R("cot_12"), tight); b.IsNear("=CSC(1.2)", R("csc_12"), tight); b.IsNear("=SEC(1.2)", R("sec_12"), tight);
        b.IsNear("=COTH(1.2)", R("coth_12"), tight); b.IsNear("=CSCH(1.2)", R("csch_12"), tight); b.IsNear("=SECH(1.2)", R("sech_12"), tight);
        // Where a formula by logarithms loses its figures: close to 1, close to 0, and far below nothing.
        b.IsNear("=ACOSH(1+1E-10)", R("acosh_near1"), tight); b.IsNear("=ASINH(-1E+10)", R("asinh_m1e10"), tight); b.IsNear("=ATANH(1E-10)", R("atanh_1em10"), tight);
        b.IsNear("=CSCH(1E-12)", R("csch_1em12"), tight);
        b.IsNumber("=ACOSH(1)", 0); b.IsNumber("=ASINH(0)", 0); b.IsNumber("=ATANH(0)", 0); b.IsNumber("=ACOT(0)", Math.PI / 2); b.IsNumber("=SEC(0)", 1); b.IsNumber("=SECH(0)", 1);
        b.IsError("=ACOSH(0.5)", ErrorCode.Num); b.IsError("=ATANH(1)", ErrorCode.Num); b.IsError("=ACOTH(1)", ErrorCode.Num); b.IsError("=ACOTH(0.5)", ErrorCode.Num);
        b.IsError("=COT(0)", ErrorCode.Div0); b.IsError("=CSC(0)", ErrorCode.Div0); b.IsError("=COTH(0)", ErrorCode.Div0); b.IsError("=CSCH(0)", ErrorCode.Div0);
        b.IsError("=COT(134217728)", ErrorCode.Num); b.IsError("=SEC(134217728)", ErrorCode.Num);

        // Rounding to a step: the examples of Excel's documentation.
        b.IsNumber("=CEILING.MATH(24.3,5)", 25); b.IsNumber("=CEILING.MATH(6.7)", 7); b.IsNumber("=CEILING.MATH(-8.1,2)", -8); b.IsNumber("=CEILING.MATH(-5.5,2,-1)", -6);
        b.IsNumber("=FLOOR.MATH(24.3,5)", 20); b.IsNumber("=FLOOR.MATH(6.7)", 6); b.IsNumber("=FLOOR.MATH(-8.1,2)", -10); b.IsNumber("=FLOOR.MATH(-5.5,2,-1)", -4);
        b.IsNumber("=CEILING.MATH(6.3,-5)", 10); b.IsNumber("=CEILING.MATH(6.3,0)", 0);
        b.IsNumber("=CEILING.PRECISE(4.3)", 5); b.IsNumber("=CEILING.PRECISE(-4.3)", -4); b.IsNumber("=CEILING.PRECISE(4.3,2)", 6); b.IsNumber("=CEILING.PRECISE(4.3,-2)", 6);
        b.IsNumber("=CEILING.PRECISE(-4.3,2)", -4); b.IsNumber("=CEILING.PRECISE(-4.3,-2)", -4); b.IsNumber("=ISO.CEILING(4.3)", 5); b.IsNumber("=ISO.CEILING(-4.3,2)", -4);
        b.IsNumber("=FLOOR.PRECISE(-3.2,-1)", -4); b.IsNumber("=FLOOR.PRECISE(3.2,1)", 3); b.IsNumber("=FLOOR.PRECISE(-3.2,1)", -4); b.IsNumber("=FLOOR.PRECISE(3.2,-1)", 3);
        b.IsNumber("=FLOOR.PRECISE(3.2)", 3); b.IsNumber("=FLOOR.PRECISE(5,0)", 0);
        b.IsNumber("=ECMA.CEILING(2.5,1)", 3); b.IsNumber("=ECMA.CEILING(-2.5,-2)", -4); b.IsNumber("=ECMA.CEILING(-2.5,2)", -2); b.IsNear("=ECMA.CEILING(0.234,0.01)", 0.24);
        b.IsError("=ECMA.CEILING(2.5,-2)", ErrorCode.Num);

        // Bits: 13 is 1101 and 25 is 11001 in twos; the largest whole number taken has 48 bits.
        b.IsNumber("=BITAND(13,25)", 9); b.IsNumber("=BITOR(23,10)", 31); b.IsNumber("=BITXOR(5,3)", 6); b.IsNumber("=BITLSHIFT(4,2)", 16); b.IsNumber("=BITRSHIFT(13,2)", 3);
        b.IsNumber("=BITLSHIFT(4,-1)", 2); b.IsNumber("=BITRSHIFT(13,-2)", 52); b.IsNumber("=BITAND(281474976710655,1)", 1); b.IsNumber("=BITLSHIFT(1,47)", 140737488355328);
        b.IsNumber("=BITOR(281474976710655,0)", 281474976710655); b.IsNumber("=BITXOR(281474976710655,1)", 281474976710654);
        b.IsError("=BITAND(-1,1)", ErrorCode.Num); b.IsError("=BITAND(1.5,1)", ErrorCode.Num); b.IsError("=BITAND(281474976710656,1)", ErrorCode.Num);
        b.IsError("=BITLSHIFT(1,48)", ErrorCode.Num); b.IsError("=BITRSHIFT(1,54)", ErrorCode.Num);

        b.IsNumber("=DELTA(5,4)", 0); b.IsNumber("=DELTA(5,5)", 1); b.IsNumber("=DELTA(0.5,0)", 0); b.IsNumber("=DELTA(0)", 1);
        b.IsNumber("=GESTEP(5,4)", 1); b.IsNumber("=GESTEP(5,5)", 1); b.IsNumber("=GESTEP(-4,-5)", 1); b.IsNumber("=GESTEP(-1)", 0); b.IsNumber("=GESTEP(4,5)", 0);
        b.IsError("=DELTA(TRUE,1)", ErrorCode.Value); b.IsError("""=GESTEP("a")""", ErrorCode.Value);

        // Numerals: 35 * 36 * 36 + 10 * 36 + 25 is 45745; the four shorter forms of 499 are Excel's own examples.
        b.IsText("=BASE(7,2)", "111"); b.IsText("=BASE(100,16)", "64"); b.IsText("=BASE(15,2,10)", "0000001111"); b.IsText("=BASE(255,16)", "FF"); b.IsText("=BASE(0,2)", "0"); b.IsText("=BASE(35,36)", "Z");
        b.IsError("=BASE(-1,2)", ErrorCode.Num); b.IsError("=BASE(1,1)", ErrorCode.Num); b.IsError("=BASE(1,37)", ErrorCode.Num);
        b.IsNumber("""=DECIMAL("FF",16)""", 255); b.IsNumber("=DECIMAL(111,2)", 7); b.IsNumber("""=DECIMAL("zap",36)""", 45745); b.IsError("""=DECIMAL("2",2)""", ErrorCode.Num);
        b.IsText("=ROMAN(499)", "CDXCIX"); b.IsText("=ROMAN(499,1)", "LDVLIV"); b.IsText("=ROMAN(499,2)", "XDIX"); b.IsText("=ROMAN(499,3)", "VDIV"); b.IsText("=ROMAN(499,4)", "ID");
        b.IsText("=ROMAN(2024)", "MMXXIV"); b.IsText("=ROMAN(3999)", "MMMCMXCIX"); b.IsText("=ROMAN(499,TRUE)", "CDXCIX"); b.IsText("=ROMAN(499,FALSE)", "ID");
        b.IsError("=ROMAN(4000)", ErrorCode.Value); b.IsError("=ROMAN(-1)", ErrorCode.Value); b.IsError("=ROMAN(1,5)", ErrorCode.Value);
        b.IsNumber("""=ARABIC("LVII")""", 57); b.IsNumber("""=ARABIC("mcmxii")""", 1912); b.IsNumber("""=ARABIC("MMXXIV")""", 2024); b.IsNumber("""=ARABIC("-IV")""", -4);
        b.IsError("""=ARABIC("ABC")""", ErrorCode.Value);

        b.Set("A1", 10).Set("A2", 20).Set("A3", 30).Set("A4", 40);
        b.IsNumber("=PERCENTOF(A1:A2,A1:A4)", 0.3); b.IsNumber("=PERCENTOF(A1,A1:A4)", 0.1); b.IsError("=PERCENTOF(A1:A2,C1:C4)", ErrorCode.Div0);
    }

    static void MoreDates()
    {
        T.Covers("ISOWEEKNUM WEEKNUM DAYS360 YEARFRAC NETWORKDAYS NETWORKDAYS.INTL WORKDAY WORKDAY.INTL DATEDIF");
        var b = new Book();
        const double tight = 4e-16;
        // 1 January 2021 was a Friday, in the last week of 2020 as ISO 8601 counts; 30 December 2024 a Monday, the
        // first day of the first week of 2025. Day 45000 is Wednesday 15 March 2023.
        b.IsNumber("=ISOWEEKNUM(DATE(2021,1,1))", 53); b.IsNumber("=ISOWEEKNUM(DATE(2024,12,30))", 1); b.IsNumber("=ISOWEEKNUM(DATE(2024,1,1))", 1);
        b.IsNumber("=ISOWEEKNUM(DATE(2023,1,1))", 52); b.IsNumber("=ISOWEEKNUM(DATE(2020,12,31))", 53); b.IsNumber("=ISOWEEKNUM(45000)", 11);
        // Weeks from Sunday unless told otherwise; the week 1 January falls in is week 1 (kind 21 is the ISO count).
        b.IsNumber("=WEEKNUM(DATE(2024,1,1))", 1); b.IsNumber("=WEEKNUM(DATE(2024,1,7))", 2); b.IsNumber("=WEEKNUM(DATE(2024,1,7),2)", 1); b.IsNumber("=WEEKNUM(DATE(2024,12,31))", 53);
        b.IsNumber("=WEEKNUM(DATE(2024,12,31),21)", 1); b.IsNumber("=WEEKNUM(DATE(2021,1,1),21)", 53); b.IsNumber("=WEEKNUM(DATE(2023,1,1),2)", 1); b.IsNumber("=WEEKNUM(DATE(2023,1,2),2)", 2);
        b.IsNumber("=WEEKNUM(DATE(2024,1,2),12)", 2); b.IsNumber("=WEEKNUM(DATE(2012,3,9))", 10); b.IsNumber("=WEEKNUM(DATE(2012,3,9),2)", 11); b.IsError("=WEEKNUM(45000,3)", ErrorCode.Num);

        // A year of twelve months of thirty days.
        b.IsNumber("=DAYS360(DATE(2011,1,30),DATE(2011,2,1))", 1); b.IsNumber("=DAYS360(DATE(2011,1,1),DATE(2011,12,31))", 360); b.IsNumber("=DAYS360(DATE(2011,1,1),DATE(2011,2,1))", 30);
        b.IsNumber("=DAYS360(DATE(2024,1,30),DATE(2024,12,31))", 330); b.IsNumber("=DAYS360(DATE(2024,1,1),DATE(2024,12,31),TRUE)", 359); b.IsNumber("=DAYS360(DATE(2024,3,1),DATE(2024,1,1))", -60);
        // From 1 January to 30 July 2012 is 211 days, or 209 by thirty-day months. Over more than a year the actual
        // count is divided by the mean length of the years it touches: 2012 to 2015 are 365.25 days each.
        b.IsNear("=YEARFRAC(DATE(2012,1,1),DATE(2012,7,30))", 209.0 / 360, tight); b.IsNear("=YEARFRAC(DATE(2012,1,1),DATE(2012,7,30),1)", 211.0 / 366, tight);
        b.IsNear("=YEARFRAC(DATE(2012,1,1),DATE(2012,7,30),2)", 211.0 / 360, tight); b.IsNear("=YEARFRAC(DATE(2012,1,1),DATE(2012,7,30),3)", 211.0 / 365, tight);
        b.IsNear("=YEARFRAC(DATE(2012,1,1),DATE(2012,7,30),4)", 209.0 / 360, tight); b.IsNear("=YEARFRAC(DATE(2012,1,1),DATE(2015,1,1),1)", 1096 / 365.25, tight);
        b.IsNear("=YEARFRAC(DATE(2012,7,30),DATE(2012,1,1))", 209.0 / 360, tight); b.IsError("=YEARFRAC(1,2,5)", ErrorCode.Num);

        // January 2024 began on a Monday: 23 days from Monday to Friday, four Sundays, five Mondays. Day 45292 is
        // 1 January 2024, 45306 the 15th, 45297 Saturday the 6th.
        b.Set("H1", 45292).Set("H2", 45306).Set("H3", 45297);
        b.IsNumber("=NETWORKDAYS(DATE(2024,1,1),DATE(2024,1,31))", 23); b.IsNumber("=NETWORKDAYS(DATE(2024,1,31),DATE(2024,1,1))", -23);
        b.IsNumber("=NETWORKDAYS(DATE(2024,1,1),DATE(2024,1,31),DATE(2024,1,1))", 22); b.IsNumber("=NETWORKDAYS(DATE(2024,1,1),DATE(2024,1,31),H1:H3)", 21);
        b.IsNumber("=NETWORKDAYS(DATE(2024,1,6),DATE(2024,1,7))", 0); b.IsNumber("=NETWORKDAYS(DATE(2024,1,5),DATE(2024,1,8))", 2);
        b.IsNumber("=NETWORKDAYS.INTL(DATE(2024,1,1),DATE(2024,1,31),11)", 27); b.IsNumber("=NETWORKDAYS.INTL(DATE(2024,1,1),DATE(2024,1,31),7)", 23);
        b.IsNumber("=NETWORKDAYS.INTL(DATE(2024,1,1),DATE(2024,1,31),2)", 22); b.IsNumber("""=NETWORKDAYS.INTL(DATE(2024,1,1),DATE(2024,1,31),"0000011")""", 23);
        b.IsNumber("""=NETWORKDAYS.INTL(DATE(2024,1,1),DATE(2024,1,31),"1000001",H1:H3)""", 21);
        b.IsNumber("=WORKDAY(45292,10)", 45306); b.IsNumber("=WORKDAY(45292,-1)", 45289); b.IsNumber("=WORKDAY(45292,0)", 45292); b.IsNumber("=WORKDAY(45297,1)", 45299);
        b.IsNumber("=WORKDAY(45292,10,45293)", 45307); b.IsNumber("=WORKDAY(45291,10,H1:H3)", 45307);
        b.IsNumber("=WORKDAY.INTL(45292,10,11)", 45303); b.IsNumber("""=WORKDAY.INTL(45292,5,"0000011")""", 45299); b.IsError("""=WORKDAY.INTL(45292,5,"1111111")""", ErrorCode.Value);

        // Days over and above whole months, and over and above whole years.
        b.IsNumber("""=DATEDIF(DATE(2024,1,15),DATE(2024,3,20),"MD")""", 5); b.IsNumber("""=DATEDIF(DATE(2024,1,15),DATE(2024,3,10),"MD")""", 24);
        b.IsNumber("""=DATEDIF(DATE(2023,6,15),DATE(2024,3,10),"YD")""", 269); b.IsNumber("""=DATEDIF(DATE(2023,6,15),DATE(2023,9,20),"YD")""", 97);
    }

    static void MoreText()
    {
        T.Covers("CLEAN TEXTAFTER TEXTBEFORE TEXTSPLIT VALUETOTEXT ARRAYTOTEXT HYPERLINK");
        var b = new Book();
        b.Set("A1", "x").Set("B1", 2).Set("A2", "y").Set("B2", true);
        b.IsText("""=CLEAN("a"&UNICHAR(7)&"b")""", "ab"); b.IsText("""=CLEAN(UNICHAR(9)&"x"&UNICHAR(10))""", "x"); b.IsNumber("""=LEN(CLEAN(REPT(UNICHAR(31),3)&"q"))""", 1); b.IsText("=CLEAN(12)", "12");

        b.IsText("""=TEXTAFTER("a-b-c","-")""", "b-c"); b.IsText("""=TEXTAFTER("a-b-c","-",2)""", "c"); b.IsText("""=TEXTAFTER("a-b-c","-",-1)""", "c"); b.IsText("""=TEXTAFTER("a-b-c","-",-2)""", "b-c");
        b.IsError("""=TEXTAFTER("a-b-c","x")""", ErrorCode.NA); b.IsText("""=TEXTAFTER("a-b-c","x",,,,"none")""", "none"); b.IsText("""=TEXTAFTER("aXbxc","x",1,1)""", "bxc"); b.IsText("""=TEXTAFTER("aXbxc","x")""", "c");
        b.IsError("""=TEXTAFTER("a-b-c","-",0)""", ErrorCode.Value); b.IsError("""=TEXTAFTER("a-b-c","-",3)""", ErrorCode.NA); b.IsText("""=TEXTAFTER("a-b-c","-",3,,1)""", ""); b.IsText("""=TEXTAFTER("a-b_c",{"-","_"},2)""", "c");
        b.IsText("""=TEXTBEFORE("a-b-c","-")""", "a"); b.IsText("""=TEXTBEFORE("a-b-c","-",2)""", "a-b"); b.IsText("""=TEXTBEFORE("a-b-c","-",-1)""", "a-b"); b.IsText("""=TEXTBEFORE("a-b-c","-",3,,1)""", "a-b-c");
        b.IsError("""=TEXTBEFORE("a-b-c","x")""", ErrorCode.NA); b.IsText("""=TEXTBEFORE("Red riding hood's, red hood","hood")""", "Red riding "); b.IsText("""=TEXTAFTER("Red riding hood's, red hood","red")""", " hood");

        b.F("D1", """=TEXTSPLIT("a,b,c",",")""").F("D3", """=TEXTSPLIT("a,b;c",",",";")""").F("D6", """=TEXTSPLIT("a,b;c",",",";",,,"-")""").F("D9", """=TEXTSPLIT("a,,b",",",,TRUE)""").F("H1", """=TEXTSPLIT("a;b",,";")""");
        b.F("H4", """=TEXTSPLIT("a,,b",",")""");
        b.Calc();
        b.Text("D1", "a"); b.Text("E1", "b"); b.Text("F1", "c"); b.Empty("G1"); b.Empty("D2");
        b.Text("D3", "a"); b.Text("E3", "b"); b.Text("D4", "c"); b.Error("E4", ErrorCode.NA);
        b.Text("D6", "a"); b.Text("E6", "b"); b.Text("D7", "c"); b.Text("E7", "-");
        b.Text("D9", "a"); b.Text("E9", "b"); b.Empty("F9");
        b.Text("H1", "a"); b.Text("H2", "b"); b.Empty("I1");
        b.Text("H4", "a"); b.Text("I4", ""); b.Text("J4", "b");

        b.IsText("=VALUETOTEXT(1.5)", "1.5"); b.IsText("""=VALUETOTEXT("a")""", "a"); b.IsText("""=VALUETOTEXT("a",1)""", "\"a\""); b.IsText("=VALUETOTEXT(TRUE)", "TRUE"); b.IsText("=VALUETOTEXT(B1,1)", "2");
        b.IsError("=VALUETOTEXT(1,2)", ErrorCode.Value);
        b.IsText("=ARRAYTOTEXT(A1:B2)", "x, 2, y, TRUE"); b.IsText("=ARRAYTOTEXT(A1:B2,1)", "{\"x\",2;\"y\",TRUE}"); b.IsText("=ARRAYTOTEXT(B1)", "2"); b.IsError("=ARRAYTOTEXT(A1:B2,2)", ErrorCode.Value);

        // Every character but letters, digits, the hyphen, the underscore and the full stop as its UTF-8 bytes: é is C3 A9, the euro sign E2 82 AC.
        b.IsText("""=ENCODEURL("a b&c/d?e=é")""", "a%20b%26c%2Fd%3Fe%3D%C3%A9"); b.IsText("""=ENCODEURL("A-z_0.9")""", "A-z_0.9"); b.IsText("""=ENCODEURL("€")""", "%E2%82%AC");
        b.IsText("""=HYPERLINK("http://x","name")""", "name"); b.IsText("""=HYPERLINK("http://x")""", "http://x"); b.IsNumber("""=HYPERLINK("http://x",5)""", 5);
    }

    static void Shapes()
    {
        T.Covers("CHOOSECOLS CHOOSEROWS TAKE DROP HSTACK VSTACK TOCOL TOROW WRAPROWS WRAPCOLS EXPAND SORTBY XMATCH XLOOKUP ADDRESS AREAS ISREF SHEET SHEETS TRIMRANGE");
        var b = new Book();
        // A1:C3 holds 1 to 9, row by row; E1:E3 three letters and F1:F3 their order.
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++) b.S.SetNumber(r, c, r * 3 + c + 1);
        b.Set("E1", "c").Set("E2", "a").Set("E3", "b").Set("F1", 3).Set("F2", 1).Set("F3", 2);
        b.F("H1", "=CHOOSECOLS(A1:C3,3,1)").F("K1", "=CHOOSEROWS(A1:C3,-1)").F("H5", "=TAKE(A1:C3,2)").F("L5", "=TAKE(A1:C3,-1,2)").F("O5", "=TAKE(A1:C3,,-1)");
        b.F("H9", "=DROP(A1:C3,1)").F("L9", "=DROP(A1:C3,,2)").F("H13", "=HSTACK(A1:A2,B1:B3)").F("K13", "=VSTACK(A1:B1,C1)").F("N13", "=TOCOL(A1:B2)").F("O13", "=TOCOL(A1:B2,,TRUE)");
        b.F("H18", "=TOROW(A1:B2)").F("H20", "=WRAPROWS(A1:A3,2)").F("K20", "=WRAPCOLS({1,2,3,4,5},2,0)").F("H24", "=EXPAND(A1:B2,3,3,0)").F("L24", "=SORTBY(E1:E3,F1:F3)").F("M24", "=SORTBY(E1:E3,F1:F3,-1)");
        b.F("N24", "=SORTBY(A1:C3,F1:F3,-1)");
        b.Calc();
        b.Number("H1", 3); b.Number("I1", 1); b.Number("H2", 6); b.Number("I2", 4); b.Number("H3", 9); b.Number("I3", 7); b.Empty("J1"); b.Empty("H4");
        b.Number("K1", 7); b.Number("L1", 8); b.Number("M1", 9); b.Empty("K2");
        b.Number("H5", 1); b.Number("I5", 2); b.Number("J5", 3); b.Number("H6", 4); b.Number("J6", 6); b.Empty("H7");
        b.Number("L5", 7); b.Number("M5", 8); b.Empty("N5"); b.Empty("L6");
        b.Number("O5", 3); b.Number("O6", 6); b.Number("O7", 9); b.Empty("O8");
        b.Number("H9", 4); b.Number("I9", 5); b.Number("J9", 6); b.Number("H10", 7); b.Number("J10", 9); b.Empty("H11");
        b.Number("L9", 3); b.Number("L10", 6); b.Number("L11", 9); b.Empty("M9");
        b.Number("H13", 1); b.Number("I13", 2); b.Number("H14", 4); b.Number("I14", 5); b.Error("H15", ErrorCode.NA); b.Number("I15", 8);
        b.Number("K13", 1); b.Number("L13", 2); b.Number("K14", 3); b.Error("L14", ErrorCode.NA);
        b.Number("N13", 1); b.Number("N14", 2); b.Number("N15", 4); b.Number("N16", 5); b.Empty("N17");
        b.Number("O13", 1); b.Number("O14", 4); b.Number("O15", 2); b.Number("O16", 5);
        b.Number("H18", 1); b.Number("I18", 2); b.Number("J18", 4); b.Number("K18", 5); b.Empty("L18");
        b.Number("H20", 1); b.Number("I20", 4); b.Number("H21", 7); b.Error("I21", ErrorCode.NA);
        b.Number("K20", 1); b.Number("K21", 2); b.Number("L20", 3); b.Number("L21", 4); b.Number("M20", 5); b.Number("M21", 0);
        b.Number("H24", 1); b.Number("I24", 2); b.Number("J24", 0); b.Number("H25", 4); b.Number("I25", 5); b.Number("J25", 0); b.Number("H26", 0); b.Number("I26", 0); b.Number("J26", 0);
        b.Text("L24", "a"); b.Text("L25", "b"); b.Text("L26", "c"); b.Text("M24", "c"); b.Text("M25", "b"); b.Text("M26", "a");
        b.Number("N24", 1); b.Number("O24", 2); b.Number("P24", 3); b.Number("N25", 7); b.Number("P25", 9); b.Number("N26", 4); b.Number("P26", 6);
        b.IsNumber("=SUM(TAKE(A1:C3,1))", 6); b.IsNumber("=SUM(DROP(A1:C3,1,1))", 28); b.IsNumber("=ROWS(VSTACK(A1:C3,A1:C3))", 6); b.IsNumber("=COLUMNS(HSTACK(A1:C3,A1:A3))", 4);
        b.IsNumber("=SUM(TOCOL(A1:C3))", 45); b.IsNumber("=INDEX(TOROW(A1:C3,,TRUE),4)", 2);
        b.IsError("=CHOOSECOLS(A1:C3,4)", ErrorCode.Value); b.IsError("=CHOOSEROWS(A1:C3,0)", ErrorCode.Value); b.IsError("=TAKE(A1:C3,0)", ErrorCode.Calc); b.IsError("=DROP(A1:C3,3)", ErrorCode.Calc);
        b.IsError("=EXPAND(A1:B2,1)", ErrorCode.Value); b.IsError("=WRAPROWS(A1:B2,2)", ErrorCode.Value); b.IsError("=SORTBY(A1:A3,F1:F2)", ErrorCode.Value); b.IsError("=TOCOL(A1:B2,4)", ErrorCode.Value);

        // Places: exact, the next smaller, the next larger, with wildcards, from the end, and by halving in sorted data.
        b.IsNumber("=XMATCH(5,{1,3,5,7})", 3); b.IsNumber("=XMATCH(4,{1,3,5,7},-1)", 2); b.IsNumber("=XMATCH(4,{1,3,5,7},1)", 3); b.IsError("=XMATCH(4,{1,3,5,7})", ErrorCode.NA);
        b.IsNumber("""=XMATCH("b*",{"apple","banana"},2)""", 2); b.IsNumber("=XMATCH(3,{3,1,3},0,-1)", 3); b.IsNumber("=XMATCH(3,{3,1,3})", 1);
        b.IsNumber("=XMATCH(5,{1,3,5,7},0,2)", 3); b.IsNumber("=XMATCH(6,{1,3,5,7},-1,2)", 3); b.IsNumber("=XMATCH(6,{1,3,5,7},1,2)", 4); b.IsNumber("=XMATCH(5,{7,5,3,1},0,-2)", 2);
        b.IsNumber("=XMATCH(8,B1:B3)", 3); b.IsNumber("""=XMATCH("a",E1:E3)""", 2); b.IsError("=XMATCH(8,A1:C3)", ErrorCode.Value); b.IsError("=XMATCH(5,{1,3,5,7},4)", ErrorCode.Value);
        // A column written past its last cell in use is as long as it was written: three answers do not go with ten
        // places, ten do, and an empty key finds the first empty cell, the fourth.
        b.IsError("=XLOOKUP(8,B1:B10,{1;2;3})", ErrorCode.Value); b.IsNumber("=XLOOKUP(8,B1:B10,SEQUENCE(10))", 3); b.IsNumber("=XLOOKUP(G1,B1:B10,SEQUENCE(10))", 4);
        b.IsNumber("=XMATCH(G1,B1:B10)", 4); b.IsNumber("=XMATCH(G1,B1:B10,0,-1)", 10);
        b.IsText("""=XLOOKUP(6,{1,3,5,7},{"a","b","c","d"},,-1,2)""", "c"); b.IsText("""=XLOOKUP(6,{1,3,5,7},{"a","b","c","d"},,1,2)""", "d"); b.IsText("""=XLOOKUP(5,{7,5,3,1},{"a","b","c","d"},,0,-2)""", "b");

        // The examples of Excel's documentation, and the last cell of a sheet. The documentation's example with a
        // workbook's name has quotation marks round it that a later Excel may not write: not calculated here.
        b.IsText("=ADDRESS(2,3)", "$C$2"); b.IsText("=ADDRESS(2,3,2)", "C$2"); b.IsText("=ADDRESS(2,3,2,FALSE)", "R2C[3]"); b.IsError("""=ADDRESS(2,3,1,FALSE,"[Book1]Sheet1")""", ErrorCode.Unsupported);
        b.IsText("""=ADDRESS(2,3,1,FALSE,"EXCEL SHEET")""", "'EXCEL SHEET'!R2C3"); b.IsText("=ADDRESS(5,28,3)", "$AB5"); b.IsText("=ADDRESS(5,28,4)", "AB5"); b.IsText("=ADDRESS(5,28,4,FALSE)", "R[5]C[28]");
        b.IsText("""=ADDRESS(1,1,,,"Sheet2")""", "Sheet2!$A$1"); b.IsText("=ADDRESS(1048576,16384)", "$XFD$1048576"); b.IsError("=ADDRESS(0,1)", ErrorCode.Value); b.IsError("=ADDRESS(1,16385)", ErrorCode.Value);

        b.IsNumber("=AREAS(A1:C3)", 1); b.IsLogical("=ISREF(A1)", true); b.IsLogical("=ISREF(A1:C3)", true); b.IsLogical("=ISREF(5)", false); b.IsLogical("""=ISREF("A1")""", false);
        b.W.AddSheet("Second");
        b.IsNumber("=SHEET()", 1); b.IsNumber("=SHEETS()", 2); b.IsNumber("""=SHEET("Second")""", 2); b.IsNumber("=SHEET(Second!A1)", 2); b.IsError("""=SHEET("None")""", ErrorCode.NA);

        // R1 is empty, R2 to R5 are in use (R4 is empty), R6 to R10 are empty; nothing else stands in Q1:T10.
        b.Set("R2", 5).Set("R3", 6).Set("R5", 7);
        b.IsNumber("=ROWS(TRIMRANGE(R1:R10))", 4); b.IsNumber("=ROWS(TRIMRANGE(R1:R10,1))", 9); b.IsNumber("=ROWS(TRIMRANGE(R1:R10,2))", 5); b.IsNumber("=ROWS(TRIMRANGE(R1:R10,0))", 10);
        b.IsNumber("=SUM(TRIMRANGE(R1:R10))", 18); b.IsNumber("=COLUMNS(TRIMRANGE(Q1:T10))", 1); b.IsNumber("=ROWS(TRIMRANGE(Q1:T10))", 4);
    }

    /// <summary>These work, but nothing here vouches for them against Excel: their results are for viewing only.</summary>
    static void MoreDistributions()
    {
        T.Covers("BETA.DIST BETADIST BETA.INV BETAINV GAMMA.DIST GAMMADIST GAMMA.INV GAMMAINV GAMMA LOGNORM.DIST LOGNORMDIST LOGNORM.INV LOGINV " +
                 "WEIBULL.DIST WEIBULL HYPGEOM.DIST HYPGEOMDIST NEGBINOM.DIST NEGBINOMDIST BINOM.INV CRITBINOM BINOM.DIST.RANGE PHI GAUSS " +
                 "ERF ERF.PRECISE ERFC ERFC.PRECISE");
        var b = new Book();
        const double tight = 5e-14;
        const ErrorCode num = ErrorCode.Num, ask = ErrorCode.Unsupported;

        // ---- beta ----
        b.IsNear("=BETA.DIST(0.3,2.5,4,TRUE)", R("pbeta"), tight); b.IsNear("=BETA.DIST(0.3,2.5,4,FALSE)", R("dbeta"), tight); b.IsNear("=BETADIST(0.3,2.5,4)", R("pbeta"), tight);
        b.IsNear("=BETA.DIST(3,2.5,4,TRUE,1,6)", R("pbeta_ab"), tight); b.IsNear("=BETA.DIST(3,2.5,4,FALSE,1,6)", R("dbeta_ab"), tight); b.IsNear("=BETADIST(3,2.5,4,1,6)", R("pbeta_ab"), tight);
        b.IsNear("=BETA.DIST(0.00001,0.4,250,TRUE)", R("pbeta_small"), tight); b.IsNear("=BETA.DIST(0.52,2000,1900,TRUE)", R("pbeta_big"), tight); b.IsNear("=BETA.DIST(0.52,2000,1900,FALSE)", R("dbeta_big"), tight);
        b.IsNear("=BETA.DIST(0.2,0.5,0.5,FALSE)", R("dbeta_halves"), tight); b.IsNear("=BETA.DIST(0.2,0.5,3,FALSE)", R("dbeta_low_a"), tight);
        b.IsNear("=BETA.DIST(0.2,3,0.5,FALSE)", R("dbeta_low_b"), tight); b.IsNear("=BETA.DIST(0.2,1,4,FALSE)", R("dbeta_flat"), tight);
        // A shape of exactly 1: the density is a power, which is the count of none or of all in PointProbability.
        b.IsNear("=BETA.DIST(0.05,1,4,FALSE)", 4 * 0.95 * 0.95 * 0.95, tight); b.IsNear("=BETA.DIST(0.95,4,1,FALSE)", 4 * 0.95 * 0.95 * 0.95, tight);
        b.IsNear("=BETA.DIST(0.5,4,1,FALSE)", 0.5, tight); b.IsNear("=NEGBINOM.DIST(0,4,0.35,FALSE)", 0.35 * 0.35 * 0.35 * 0.35, tight);
        b.IsNumber("=BETA.DIST(0,2,3,TRUE)", 0); b.IsNumber("=BETA.DIST(1,2,3,TRUE)", 1); b.IsNumber("=BETA.DIST(0,2,3,FALSE)", 0); b.IsNumber("=BETA.DIST(1,2,3,FALSE)", 0);
        b.IsNear("=BETA.INV(0.8,2.5,4)", R("qbeta"), tight); b.IsNear("=BETAINV(0.8,2.5,4)", R("qbeta"), tight); b.IsNear("=BETA.INV(0.8,2.5,4,1,6)", R("qbeta_ab"), tight);
        b.IsNear("=BETA.INV(0.000000001,0.4,250)", R("qbeta_small"), tight); b.IsNear("=BETA.DIST(BETA.INV(0.37,3,7),3,7,TRUE)", 0.37, tight);
        b.IsError("=BETA.DIST(0.3,0,4,TRUE)", num); b.IsError("=BETA.DIST(0.3,2,-1,TRUE)", num); b.IsError("=BETA.DIST(1.2,2,3,TRUE)", num); b.IsError("=BETA.DIST(3,2,3,TRUE,4,6)", num);
        b.IsError("=BETA.DIST(3,2,3,TRUE,6,1)", num); b.IsError("=BETA.DIST(0,0.5,3,FALSE)", num); b.IsError("=BETA.DIST(1,3,0.5,FALSE)", num);
        b.IsError("=BETA.INV(0,2,3)", num); b.IsError("=BETA.INV(1.1,2,3)", num); b.IsError("=BETA.INV(0.5,-1,3)", num); b.IsError("""=BETA.DIST("a",2,3,TRUE)""", ErrorCode.Value);
        // Excel's answers at the edges; between limits of its own it shows 0 for a density that is a number: not calculated.
        b.IsError("=BETA.DIST(0,1,3,FALSE)", num); b.IsError("=BETA.DIST(1,3,1,FALSE)", num); b.IsError("=BETA.INV(1,2,3)", num); b.IsError("=BETA.INV(0.5,2,3,6,1)", num);
        b.IsError("=BETA.DIST(2,1,3,FALSE,2,6)", ask); b.IsNear("=BETA.DIST(0.3,2,3,TRUE,,2)", 0.10951875, tight); b.IsNear("=BETADIST(0.3,2,3,0,)", 0.3483, tight);
        b.IsError("=BETADIST(0.3,2,3,0,ZZ1)", num);      // an empty cell is the number 0
        // A shape next to 1 or to nothing beside a larger one, by R.
        b.IsNear("=BETA.DIST(0.4,2,0.0000001,FALSE)", 6.666666992782888e-08, tight); b.IsNear("=BETA.DIST(0.4,2,1.0000001,FALSE)", 0.80000007913394944, tight);
        // The logarithm of the gamma function next to 1 and 2, worked out exactly: R's own is right to 1 part in 10^9 there.
        b.IsNear("=GAMMALN(0.9999999)", 5.77215746844419312e-08, tight); b.IsNear("=GAMMALN(1.0000001)", -5.77215582991850704e-08, tight);
        b.IsNear("=GAMMALN(1.9999999)", -4.22784303098612962e-08, tight); b.IsNear("=GAMMALN(2.0000001)", 4.22784366653249808e-08, tight);

        // ---- gamma ----
        b.IsNear("=GAMMA.DIST(4.2,2.5,1.7,TRUE)", R("pgamma"), tight); b.IsNear("=GAMMA.DIST(4.2,2.5,1.7,FALSE)", R("dgamma"), tight); b.IsNear("=GAMMADIST(4.2,2.5,1.7,TRUE)", R("pgamma"), tight);
        b.IsNear("=GAMMA.DIST(0.3,0.4,2,FALSE)", R("dgamma_low"), tight); b.IsNear("=GAMMA.DIST(99000,100000,1,FALSE)", R("dgamma_big"), tight);
        b.IsNear("=GAMMA.DIST(99000,100000,1,TRUE)", R("pgamma_big"), tight); b.IsNear("=GAMMA.DIST(0.3,1,2,FALSE)", R("dgamma_exp"), tight);
        b.IsNumber("=GAMMA.DIST(0,2,3,FALSE)", 0); b.IsNumber("=GAMMA.DIST(0,2,3,TRUE)", 0);
        b.IsNear("=GAMMA.INV(0.9,2.5,1.7)", R("qgamma"), tight); b.IsNear("=GAMMAINV(0.9,2.5,1.7)", R("qgamma"), tight); b.IsNear("=GAMMA.INV(0.00000001,0.4,2)", R("qgamma_low"), tight);
        b.IsNear("=GAMMA.INV(0.999,100000,3)", R("qgamma_big"), tight); b.IsNumber("=GAMMA.INV(0,2,3)", 0);
        b.IsNear("=GAMMA(4.5)", R("gamma_45"), tight); b.IsNear("=GAMMA(-1.5)", R("gamma_m15"), tight); b.IsNear("=GAMMA(0.05)", R("gamma_005"), tight);
        b.IsNear("=GAMMA(170.7)", R("gamma_1707"), 1e-12); b.IsNear("=GAMMA(25)", R("gamma_25"), tight); b.IsNear("=GAMMA(171)", R("gamma_171"), tight);
        b.IsNumber("=GAMMA(5)", 24); b.IsNumber("=GAMMA(1)", 1); b.IsNumber("=GAMMA(13)", 479001600);
        b.IsError("=GAMMA(0)", num); b.IsError("=GAMMA(-2)", num); b.IsError("=GAMMA(172)", num); b.IsError("=GAMMA(180.5)", num);
        b.IsError("=GAMMA.DIST(-1,2,3,TRUE)", num); b.IsError("=GAMMA.DIST(1,0,3,TRUE)", num); b.IsError("=GAMMA.DIST(1,2,0,TRUE)", num); b.IsError("=GAMMA.DIST(0,0.5,3,FALSE)", num);
        b.IsError("=GAMMA.INV(1,2,3)", num); b.IsError("=GAMMA.INV(-0.1,2,3)", num); b.IsError("=GAMMA.INV(0.5,0,3)", num);
        b.IsError("=GAMMA.DIST(0,1,3,FALSE)", num);
        b.IsNumber("=GAMMA(-180.5)", 0); b.IsNumber("=GAMMA(-171.5)", 0); b.IsError("=GAMMA(171.7)", num);

        // ---- lognormal and Weibull ----
        b.IsNear("=LOGNORM.DIST(3.2,0.9,0.6,TRUE)", R("plnorm"), tight); b.IsNear("=LOGNORM.DIST(3.2,0.9,0.6,FALSE)", R("dlnorm"), tight); b.IsNear("=LOGNORMDIST(3.2,0.9,0.6)", R("plnorm"), tight);
        b.IsNear("=LOGNORM.INV(0.35,0.9,0.6)", R("qlnorm"), tight); b.IsNear("=LOGINV(0.35,0.9,0.6)", R("qlnorm"), tight);
        b.IsError("=LOGNORM.DIST(0,0,1,TRUE)", num); b.IsError("=LOGNORM.DIST(1,0,0,TRUE)", num); b.IsError("=LOGNORMDIST(-1,0,1)", num);
        b.IsError("=LOGNORM.INV(0,0,1)", num); b.IsError("=LOGNORM.INV(1,0,1)", num); b.IsError("=LOGINV(0.5,0,-1)", num);
        b.IsNear("=WEIBULL.DIST(1.8,1.4,2.2,TRUE)", R("pweibull"), tight); b.IsNear("=WEIBULL.DIST(1.8,1.4,2.2,FALSE)", R("dweibull"), tight); b.IsNear("=WEIBULL(1.8,1.4,2.2,TRUE)", R("pweibull"), tight);
        b.IsNear("=WEIBULL.DIST(0.000001,1.4,2.2,TRUE)", R("pweibull_small"), tight); b.IsNumber("=WEIBULL.DIST(0,2,3,FALSE)", 0); b.IsNumber("=WEIBULL.DIST(0,2,3,TRUE)", 0);
        b.IsError("=WEIBULL.DIST(-1,2,3,TRUE)", num); b.IsError("=WEIBULL.DIST(1,0,3,TRUE)", num); b.IsError("=WEIBULL(1,2,0,TRUE)", num);
        b.IsError("=WEIBULL.DIST(0,1,3,FALSE)", ask); b.IsError("=WEIBULL.DIST(0,0.5,3,FALSE)", ask);
        // The exponential's lower tail close to nothing, which a plain e^x - 1 loses.
        b.IsNear("=EXPON.DIST(0.000000001,0.5,TRUE)", R("pexp_small"), tight);
        // Densities and single probabilities at large degrees of freedom and means, where the textbook forms lose figures.
        b.IsNear("=T.DIST(0.5,1000000,FALSE)", R("dt_big"), tight); b.IsNear("=T.DIST(2.1,1000000000,FALSE)", R("dt_huge"), tight); b.IsNear("=T.DIST(40,3,FALSE)", R("dt_wide"), tight);
        b.IsNear("=T.DIST(0.3,1,FALSE)", R("dt_one"), tight); b.IsNear("=CHISQ.DIST(999000,1000000,FALSE)", R("dchisq_big"), tight); b.IsNear("=CHISQ.DIST(0.7,1,FALSE)", R("dchisq_one"), tight);
        b.IsNear("=F.DIST(1.01,100000,200000,FALSE)", R("df_big"), tight); b.IsNear("=F.DIST(0.5,1,7,FALSE)", R("df_one"), tight); b.IsNear("=F.DIST(2.5,2,9,FALSE)", R("df_two"), tight);
        b.IsNear("=POISSON.DIST(1000300,1000000,FALSE)", R("dpois_huge"), tight); b.IsNear("=POISSON.DIST(0,6.5,FALSE)", R("dpois_zero"), tight); b.IsNear("=POISSON.DIST(950,1000,FALSE)", R("dpois_big"), tight);

        // ---- counts ----
        b.IsNear("=HYPGEOM.DIST(3,9,12,42,FALSE)", R("dhyper"), tight); b.IsNear("=HYPGEOM.DIST(3,9,12,42,TRUE)", R("phyper"), tight); b.IsNear("=HYPGEOMDIST(3,9,12,42)", R("dhyper"), tight);
        b.IsNear("=HYPGEOM.DIST(4100,10000,40000,100000,FALSE)", R("dhyper_big"), tight); b.IsNear("=HYPGEOM.DIST(4100,10000,40000,100000,TRUE)", R("phyper_big"), tight);
        b.IsNear("=HYPGEOM.DIST(2,60,300,1000,TRUE)", R("phyper_tail"), tight); b.IsNear("=HYPGEOM.DIST(3.9,9.9,12.9,42.9,FALSE)", R("dhyper"), tight);
        b.IsError("=HYPGEOM.DIST(-1,9,12,42,TRUE)", num); b.IsError("=HYPGEOM.DIST(3,50,12,42,TRUE)", num); b.IsError("=HYPGEOM.DIST(3,9,50,42,TRUE)", num); b.IsError("=HYPGEOMDIST(3,9,12,0)", num);
        // Counts that cannot happen: 0, and 0 or 1 of so many or fewer.
        b.IsNumber("=HYPGEOM.DIST(10,9,12,42,FALSE)", 0); b.IsNumber("=HYPGEOM.DIST(10,9,12,42,TRUE)", 1); b.IsNumber("=HYPGEOM.DIST(0,0,12,42,TRUE)", 1); b.IsNumber("=HYPGEOM.DIST(0,9,0,42,TRUE)", 1);
        b.IsNumber("=HYPGEOM.DIST(0,0,0,0,TRUE)", 1); b.IsNumber("=HYPGEOM.DIST(2,0,0,0,FALSE)", 0);
        b.IsNumber("=HYPGEOM.DIST(1,40,10,42,TRUE)", 0);       // a sample of 40 from 42 with 10 marked holds 8 of them at least
        b.IsNear("=NEGBINOM.DIST(7,4,0.35,FALSE)", R("dnbinom"), tight); b.IsNear("=NEGBINOM.DIST(7,4,0.35,TRUE)", R("pnbinom"), tight); b.IsNear("=NEGBINOMDIST(7,4,0.35)", R("dnbinom"), tight);
        b.IsNear("=NEGBINOM.DIST(5200,5000,0.49,FALSE)", R("dnbinom_big"), tight); b.IsNear("=NEGBINOM.DIST(5200,5000,0.49,TRUE)", R("pnbinom_big"), tight);
        b.IsError("=NEGBINOM.DIST(-1,4,0.35,TRUE)", num); b.IsError("=NEGBINOM.DIST(7,0.5,0.35,TRUE)", num); b.IsError("=NEGBINOMDIST(7,4,1.2)", num);
        b.IsError("=NEGBINOM.DIST(7,4,1,TRUE)", num); b.IsError("=NEGBINOM.DIST(7,4,0,FALSE)", num);
        b.IsNumber("=BINOM.INV(60,0.3,0.4)", R("qbinom")); b.IsNumber("=CRITBINOM(60,0.3,0.4)", R("qbinom")); b.IsNumber("=BINOM.INV(2000000,0.37,0.975)", R("qbinom_big"));
        b.IsNumber("=BINOM.INV(500,0.1,0.000000000001)", R("qbinom_low")); b.IsNumber("=BINOM.INV(0,0.3,0.4)", 0); b.IsNumber("=BINOM.INV(60.9,0.3,0.4)", R("qbinom"));
        // The answer is the first count whose chance, as BINOM.DIST gives it, has reached alpha.
        b.IsLogical("=AND(BINOM.DIST(BINOM.INV(60,0.3,0.4),60,0.3,TRUE)>=0.4,BINOM.DIST(BINOM.INV(60,0.3,0.4)-1,60,0.3,TRUE)<0.4)", true);
        b.IsError("=BINOM.INV(-1,0.3,0.4)", num); b.IsError("=BINOM.INV(60,1.3,0.4)", num); b.IsError("=CRITBINOM(60,0.3,-0.1)", num); b.IsError("=BINOM.INV(60,0.3,1.1)", num);
        b.IsError("=BINOM.INV(60,0.3,0)", num); b.IsError("=BINOM.INV(60,0.3,1)", num); b.IsError("=BINOM.INV(60,0,0.4)", num); b.IsError("=CRITBINOM(60,1,0.4)", num);
        // The chance equals alpha: Excel answers with that count or with the next one (excel-binomial-steps.txt), so that all of these are for viewing only.
        foreach (var (step, count) in new[] { ("2,0.5,0.75", 1), ("4,0.5,0.6875", 2), ("5,0.5,0.5", 2), ("2,0.9,0.19", 1), ("2,0.5,0.25", 0), ("60,0.3,BINOM.DIST(17,60,0.3,TRUE)", 17), ("2,0.5,0.7500000000000001", 1), ("2,0.5,0.750000000000001", 1) })
        {
            T.True(b.Eval($"=BINOM.INV({step})") is { Kind: ValueKind.Number } found && found.Number == count && !b.Usable("Z100"), $"BINOM.INV({step}) is {count}, for viewing only");
        }
        b.IsNumber("=BINOM.INV(2,0.5,0.7499999)", 1); b.IsNumber("=BINOM.INV(2,0.5,0.7500001)", 2); b.IsNumber("=BINOM.INV(5,0.5,0.4999999)", 2); b.IsNumber("=BINOM.INV(5,0.5,0.5000001)", 3);
        b.IsNumber("=BINOM.INV(2,0.5,0.76)", 2); b.IsNumber("=BINOM.INV(2,0.5,0.74)", 1);
        b.IsNear("=BINOM.DIST.RANGE(60,0.3,18)", R("binom_one"), tight); b.IsNear("=BINOM.DIST.RANGE(60,0.3,15,22)", R("binom_few"), tight);
        b.IsNear("=BINOM.DIST.RANGE(2000000,0.37,730000,745000)", R("binom_across"), tight);
        // Tails seven and three standard deviations out, thousands of counts from the most probable one, and runs of
        // more than a thousand counts with both ends where the probability is: above, below and across the most
        // probable count. The values they are held to were worked out exactly (exact-binomial.py), because R's own are
        // right only to 1 part in 10^13 here. The tails come from the incomplete beta function; a sum from count to
        // count, as StatsDirect's own tails are, carries the rounding of p / (1 - p) once for every count and was 3
        // parts in 10^13 out.
        b.IsNear("=BINOM.DIST.RANGE(2000000,0.37,700000,735000)", R("binom_below"), tight);
        b.IsNear("=BINOM.DIST.RANGE(2000000,0.37,742000,760000)", R("binom_above"), tight); b.IsNear("=BINOM.DIST.RANGE(60,0.3,1,60)", R("binom_all_but"), tight);
        b.IsNear("=BINOM.DIST.RANGE(2000000,0.37,741000,742500)", R("binom_above_near"), tight); b.IsNear("=BINOM.DIST.RANGE(2000000,0.37,737000,739000)", R("binom_below_near"), tight);
        b.IsNear("=BINOM.DIST.RANGE(2000000,0.37,739500,740800)", R("binom_across_near"), tight);
        // The same tails through BINOM.DIST, whose two ends are a run from nothing and a run to every trial.
        b.IsNear("=BINOM.DIST(735000,2000000,0.37,TRUE)-BINOM.DIST(699999,2000000,0.37,TRUE)", R("binom_below"), tight);
        b.IsNear("=BINOM.DIST.RANGE(2000000,0.37,0,735000)-BINOM.DIST.RANGE(2000000,0.37,0,699999)", R("binom_below"), tight);
        b.IsNear("=BINOM.DIST.RANGE(2000000,0.37,742000,2000000)-BINOM.DIST.RANGE(2000000,0.37,760001,2000000)", R("binom_above"), tight);
        b.IsNumber("=BINOM.DIST(0,5,0,TRUE)", 1); b.IsNumber("=BINOM.DIST(0,5,0,FALSE)", 1); b.IsNumber("=BINOM.DIST(3,5,0,FALSE)", 0); b.IsNumber("=BINOM.DIST(4,5,1,TRUE)", 0);
        b.IsNumber("=BINOM.DIST(5,5,1,TRUE)", 1); b.IsNumber("=BINOM.DIST(5,5,1,FALSE)", 1); b.IsNumber("=BINOM.DIST(4,5,1,FALSE)", 0); b.IsNumber("=BINOM.DIST(5,5,0.5,TRUE)", 1);
        b.IsNear("=BINOM.DIST(0,5,0.5,TRUE)", 0.03125, tight); b.IsNear("=BINOM.DIST(4,5,0.5,TRUE)", 0.96875, tight); b.IsNear("=BINOM.DIST(5,5,0.5,FALSE)", 0.03125, tight);
        b.IsNumber("=BINOM.DIST.RANGE(60,0.3,0,60)", 1); b.IsNumber("=BINOM.DIST.RANGE(60,0,0,5)", 1); b.IsNumber("=BINOM.DIST.RANGE(60,1,0,59)", 0);
        b.IsError("=BINOM.DIST.RANGE(-1,0.3,1)", num); b.IsError("=BINOM.DIST.RANGE(60,1.3,1)", num); b.IsError("=BINOM.DIST.RANGE(60,0.3,61)", num);
        b.IsError("=BINOM.DIST.RANGE(60,0.3,20,10)", num); b.IsError("=BINOM.DIST.RANGE(60,0.3,20,61)", num); b.IsLogical("=BINOM.DIST.RANGE(60,0.3,20,)=BINOM.DIST.RANGE(60,0.3,20)", true);

        // ---- the normal curve's kin ----
        b.IsNear("=PHI(0.7)", R("phi_07"), tight); b.IsNear("=GAUSS(1.5)", R("gauss_15"), tight); b.IsNear("=GAUSS(1/1048576)", R("gauss_small"), tight); b.IsNear("=GAUSS(-1.5)", -R("gauss_15"), tight);
        b.IsNear("=ERF(0.5)", R("erf_05"), tight); b.IsNear("=ERF.PRECISE(1.5)", R("erf_15"), tight); b.IsNear("=ERF(1/1048576)", R("erf_small"), tight); b.IsNear("=ERF(-0.5)", -R("erf_05"), tight);
        b.IsNear("=ERFC(0.5)", R("erfc_05"), tight); b.IsNear("=ERFC.PRECISE(3)", R("erfc_3"), tight); b.IsNear("=ERFC(10)", R("erfc_10"), tight); b.IsNear("=ERFC(-1)", R("erfc_m1"), tight);
        b.IsNear("=ERF(1,2)", R("erf_1_2"), tight); b.IsNear("=ERF(3,4)", R("erf_3_4"), tight); b.IsNear("=ERF(-4,-3)", R("erf_m4_m3"), tight);
        b.IsNear("=ERF(-0.5,0.25)", R("erf_m05_025"), tight); b.IsNear("=ERF(2,1)", -R("erf_1_2"), tight); b.IsNumber("=ERF(0)", 0); b.IsNumber("=ERFC(0)", 1);
        b.IsError("=ERF(1,)", ErrorCode.NA); b.IsError("""=ERF("a")""", ErrorCode.Value); b.IsError("""=PHI("a")""", ErrorCode.Value);

        // Each is on the checked list: its result may enter an analysis. One that is not calculated may not.
        b.F("A1", "=BETA.INV(0.8,2.5,4)").F("A2", "=ERF(1,2)").F("A3", "=BINOM.INV(2,0.5,0.25)");
        b.Calc();
        T.True(b.Usable("A1") && b.Usable("A2") && !b.Usable("A3"), "results of the new functions are usable; one that is not calculated is not");
    }

    static void Significance()
    {
        T.Covers("T.TEST TTEST F.TEST FTEST CHISQ.TEST CHITEST Z.TEST ZTEST");
        var b = Data();
        const double tight = 5e-14;

        // ---- t ----
        b.IsNear("=T.TEST(A1:A20,A21:A40,2,1)", R("ttest_paired"), tight); b.IsNear("=TTEST(A1:A20,A21:A40,2,1)", R("ttest_paired"), tight); b.IsNear("=T.TEST(A1:A20,A21:A40,1,1)", R("ttest_paired") / 2, tight);
        b.IsNear("=T.TEST(A1:A15,A16:A40,2,2)", R("ttest_equal"), tight); b.IsNear("=T.TEST(A1:A15,A16:A40,2,3)", R("ttest_welch"), tight); b.IsNear("=T.TEST(A1:A15,A16:A40,1,3)", R("ttest_welch") / 2, tight);
        b.IsNear("=T.TEST(A1:A40,B1:B40,2,3)", R("ttest_far"), tight); b.IsNear("=T.TEST(A1:A40,B1:B40,2,1)", R("ttest_paired_far"), tight); b.IsNear("=T.TEST(A1:A40,B1:B40,2,2)", R("ttest_equal_far"), tight);
        b.IsNear("=T.TEST(A1:A40,B1:B40,2.9,3.7)", R("ttest_far"), tight);          // tails and type are taken as whole numbers
        b.IsNear("=T.TEST(B1:B40,A1:A40,1,3)", R("ttest_far") / 2, tight);          // one tail is the smaller one whichever sample is larger
        b.IsNear("=T.TEST(A:A,B:B,2,1)", R("ttest_paired_far"), tight); b.IsNear("=T.TEST(A:A,B:B,2,3)", R("ttest_far"), tight);     // the empty cells below count for nothing
        b.IsError("=T.TEST(A1:A20,A21:A39,2,1)", ErrorCode.NA); b.IsError("=T.TEST(A1:A20,A21:A40,3,1)", ErrorCode.Num); b.IsError("=T.TEST(A1:A20,A21:A40,2,4)", ErrorCode.Num);
        b.IsError("=T.TEST(A1:A20,A21:A40,0,1)", ErrorCode.Num); b.IsError("""=T.TEST(A1:A20,A21:A40,"two",1)""", ErrorCode.Value);
        b.IsError("=T.TEST(A1,A2:A40,2,3)", ErrorCode.Div0); b.IsError("=T.TEST(A1,A2,2,2)", ErrorCode.Div0); b.IsError("=T.TEST(A1,A2:A40,2,2)", ErrorCode.Div0); b.IsError("=T.TEST(5,A2:A40,2,3)", ErrorCode.Div0);

        // Samples with text, a logical value and an empty cell among the numbers; one that is all the same; one with an error.
        double[] left = [1, 2, 0, 4, 5], right = [2, 4, 6, 8, 11];
        for (int i = 0; i < 5; i++)
        {
            b.Set($"R{i + 1}", left[i]); b.Set($"S{i + 1}", right[i]); b.Set($"Q{i + 1}", 7.5); b.Set($"W{i + 1}", right[i]);
            if (i != 2) b.Set($"U{i + (i < 2 ? 1 : 0)}", left[i]);
        }
        b.Set("R3", "x"); b.F("W3", "=1/0");
        T.True(b.Eval("=T.TEST(R1:R5,S1:S5,2,2)=T.TEST(U1:U4,S1:S5,2,2)").Boolean, "text among the numbers of a sample counts for nothing in the unpaired tests");
        T.True(b.Eval("=F.TEST(R1:R5,S1:S5)=F.TEST(U1:U4,S1:S5)").Boolean, "nor in F.TEST");
        // In the paired test a number whose partner is text or empty is left out with it, a column beside a row too
        // (t.test of R on the pairs that remain).
        b.IsNear("=T.TEST(R1:R5,S1:S5,2,1)", 0.06093074307057994, tight); b.IsNear("=T.TEST(A1:A5,S1:W1,2,1)", 0.0010832509303898908, tight);
        b.IsError("=T.TEST(Q1:Q5,Q1:Q5,2,1)", ErrorCode.Div0); b.IsError("=T.TEST(Q1:Q5,Q1:Q5,2,3)", ErrorCode.Div0); b.IsError("=F.TEST(Q1:Q5,A1:A40)", ErrorCode.Div0);
        b.IsError("=T.TEST(W1:W5,S1:S5,2,2)", ErrorCode.Div0); b.IsError("=T.TEST(S1:S5,W1:W5,2,1)", ErrorCode.Div0); b.IsError("=F.TEST(W1:W5,S1:S5)", ErrorCode.Div0);

        // ---- F and z ----
        b.IsNear("=F.TEST(A1:A15,A16:A40)", R("ftest"), tight); b.IsNear("=FTEST(A1:A15,A16:A40)", R("ftest"), tight); b.IsNear("=F.TEST(A1:A40,B1:B40)", R("ftest_xy"), tight);
        b.IsNear("=F.TEST(B1:B40,A1:A40)", R("ftest_xy"), tight); b.IsError("=F.TEST(A1,A2:A40)", ErrorCode.Div0);
        b.IsNear("=Z.TEST(A1:A40,68)", R("ztest"), tight); b.IsNear("=ZTEST(A1:A40,68)", R("ztest"), tight); b.IsNear("=Z.TEST(A1:A40,68,11)", R("ztest_sigma"), tight);
        // Twenty standard errors out a last-figure difference in the mean is 400 times as large in the tail area.
        b.IsNear("=Z.TEST(A1:A40,40)", R("ztest_far"), 1e-12); b.IsNear("=Z.TEST(A:A,68)", R("ztest"), tight);
        b.IsError("=Z.TEST(Y1:Y5,3)", ErrorCode.NA); b.IsError("=Z.TEST(A1,3)", ErrorCode.Div0); b.IsError("=Z.TEST(Q1:Q5,3)", ErrorCode.Div0); b.IsError("=Z.TEST(W1:W5,3)", ErrorCode.Div0);
        b.IsError("=Z.TEST(A1:A40,68,0)", ErrorCode.Num); b.IsError("=Z.TEST(A1:A40,68,)", ErrorCode.Num); b.IsError("=Z.TEST(A1,68,11)", ErrorCode.Div0);

        // ---- chi-square: counts beside the counts expected, as two rows of three and as one row of six ----
        double[] counts = [12, 5, 9, 14, 18, 7], expected = [10.5, 6.5, 11.5, 11.5, 17.5, 7.5];
        string[] cells = ["F1", "G1", "H1", "F2", "G2", "H2"], beside = ["F4", "G4", "H4", "F5", "G5", "H5"];
        for (int i = 0; i < 6; i++)
        {
            b.Set(cells[i], counts[i]); b.Set(beside[i], expected[i]);
            b.Set($"{(char)('J' + i)}1", counts[i]); b.Set($"{(char)('J' + i)}2", expected[i]);
            b.Set($"{(char)('J' + i)}4", counts[i]); b.Set($"{(char)('J' + i)}5", i == 4 ? 0 : expected[i]); b.Set($"{(char)('J' + i)}6", i == 4 ? -1 : expected[i]);
        }
        b.IsNear("=CHISQ.TEST(F1:H2,F4:H5)", R("chisq_test_2x3"), tight); b.IsNear("=CHITEST(F1:H2,F4:H5)", R("chisq_test_2x3"), tight); b.IsNear("=CHISQ.TEST(J1:O1,J2:O2)", R("chisq_test_row"), tight);
        b.IsError("=CHISQ.TEST(F1:H2,F4:H4)", ErrorCode.NA); b.IsError("=CHISQ.TEST(F1,F4)", ErrorCode.NA); b.IsError("=CHISQ.TEST(J4:O4,J5:O5)", ErrorCode.Div0);
        // The shape of the counts gives the degrees of freedom, whatever the shape of the counts expected; an empty row
        // of the table counts among them. (pchisq of R: 2 degrees of freedom, and 4.)
        b.IsNear("=CHISQ.TEST(F1:H2,J2:O2)", 0.42848156463205211, tight); b.IsNear("=CHISQ.TEST(F1:H3,F4:H6)", 0.79162293207742018, tight);
        b.IsError("=CHISQ.TEST(J4:O4,J6:O6)", ErrorCode.Num);
        // A count, or a count expected, below nothing: Excel answers as long as the sum stays above nothing.
        for (int i = 0; i < 6; i++) { b.Set($"{(char)('J' + i)}8", i == 4 ? 0 : counts[i]); b.Set($"{(char)('J' + i)}9", i == 4 ? -0.001 : expected[i]); b.Set($"{(char)('J' + i)}10", i == 4 ? -2 : counts[i]); }
        b.IsNear("=CHISQ.TEST(J8:O8,J9:O9)", 0.89144354646784918, tight); b.IsNear("=CHISQ.TEST(J10:O10,J2:O2)", 0.00028185593014279393, tight);
        // (The last is the exact value, worked out to sixty figures: R's own is 3.5E-12 of it away.)
        // A table written with rows below the last one the sheet has in use: they count among its rows. (Here the sheet ends at row 2.)
        var small = new Book();
        small.Set("A1", 12).Set("B1", 5).Set("A2", 14).Set("B2", 18).Set("D1", 10.5).Set("E1", 6.5).Set("D2", 15.5).Set("E2", 16.5);
        small.F("G1", "=CHISQ.TEST(A1:B4,D1:E4)").F("G2", "=CHISQ.TEST(A1:B2,D1:E2)");
        small.Calc();
        small.Near("G1", 0.83940556020427326, tight); small.Near("G2", 0.35883553032566856, tight);
        b.IsNear("=CHISQ.TEST({12,5,9;14,18,7},{10.5,6.5,11.5;11.5,17.5,7.5})", R("chisq_test_2x3"), tight);
        T.True(b.Eval("=T.TEST(J1:O1,J2:O2,2,1)=T.TEST({12,5,9,14,18,7},{10.5,6.5,11.5,11.5,17.5,7.5},2,1)").Boolean, "arrays written in the formula are read as ranges are, in the paired test");
        T.True(b.Eval("=T.TEST(J1:O1,J2:O2,2,3)=T.TEST({12,5,9,14,18,7},{10.5,6.5,11.5,11.5,17.5,7.5},2,3)").Boolean, "and in the unpaired tests");
        T.True(b.Eval("=F.TEST(J1:O1,J2:O2)=F.TEST({12,5,9,14,18,7},{10.5,6.5,11.5,11.5,17.5,7.5})").Boolean, "and in F.TEST");
        b.Set("G1", "five");
        b.IsNear("=CHISQ.TEST(F1:H2,F4:H5)", 0.50944639552149174, tight);           // a cell of the table without a number is left out

        b.F("X1", "=T.TEST(A1:A20,A21:A40,2,1)").F("X2", "=CHISQ.TEST(J1:O1,J2:O2)").F("X3", "=Z.TEST(A1:A40,68,0)");
        b.Calc();
        T.True(b.Usable("X1") && b.Usable("X2") && !b.Usable("X3"), "the tests' results are usable; an error is not");
    }

    static void CountingAll()
    {
        T.Covers("AVERAGEA MAXA MINA STDEVA STDEVPA VARA VARPA");
        var b = new Book();
        const double tight = 5e-14;
        // 3, text, TRUE, 7.5, FALSE, an empty cell and 12: counted as 3, 0, 1, 7.5, 0 and 12.
        b.Set("A1", 3).Set("A2", "text").Set("A3", true).Set("A4", 7.5).Set("A5", false).Set("A7", 12);
        b.IsNear("=AVERAGEA(A1:A7)", R("meana"), tight); b.IsNear("=STDEVA(A1:A7)", R("sda"), tight); b.IsNear("=VARA(A1:A7)", R("vara"), tight);
        b.IsNear("=STDEVPA(A1:A7)", R("sdpa"), tight); b.IsNear("=VARPA(A1:A7)", R("varpa"), tight);
        b.IsNear("=AVERAGEA(A:A)", R("meana"), tight); b.IsNear("=AVERAGEA(A1:A3,A4:A7)", R("meana"), tight); b.IsNear("=VARA(A1:A2,A3,A4:A7)", R("vara"), tight);
        b.IsNumber("=MAXA(A1:A7)", 12); b.IsNumber("=MINA(A1:A7)", 0); b.IsNumber("=MAXA(A2:A3)", 1); b.IsNumber("=MINA(A3)", 1); b.IsNumber("=MAXA(A2)", 0);
        b.IsNumber("=MINA(A1,A4,A7)", 3); b.IsNumber("=MAXA(A6)", 0); b.IsNumber("=MINA(A6)", 0); b.IsNumber("=MAXA(-5,A2)", 0); b.IsNumber("=MINA(5,A3)", 1);
        b.IsNumber("=AVERAGEA(A2)", 0); b.IsNumber("=AVERAGEA(TRUE,A3)", 1); b.IsNumber("=MINA(INDEX(A1:A7,3))", 1);
        // Written in the formula: a logical value and text that reads as a number count, an argument left out is nothing.
        b.IsNear("""=AVERAGEA(1,TRUE,"3")""", 5.0 / 3, tight); b.IsNumber("=AVERAGEA(4,,8)", 4); b.IsNumber("=MAXA(TRUE)", 1); b.IsNumber("""=MAXA("5")""", 5); b.IsNumber("=MAXA(,)", 0);
        b.IsNumber("=STDEVPA(A1)", 0); b.IsNumber("=VARA(A2,A5)", 0); b.IsNumber("=AVERAGEA({1,2,6})", 3); b.IsNumber("=MAXA({1,2;6,4})", 6);
        b.IsError("=AVERAGEA(A6)", ErrorCode.Div0); b.IsError("=STDEVA(A1)", ErrorCode.Div0); b.IsError("=VARPA(A6)", ErrorCode.Div0); b.IsError("""=AVERAGEA("abc")""", ErrorCode.Value);
        b.IsError("""=MINA("abc",1)""", ErrorCode.Value);
        // In an array that is not a range AVERAGEA counts text as 0 and passes over logical values; the others pass over both.
        b.IsNumber("""=AVERAGEA({1,"a",TRUE})""", 0.5); b.IsNumber("""=MAXA({-1,"a"})""", -1); b.IsNumber("=MINA({5,TRUE})", 5); b.IsError("""=VARA({1,TRUE,"x"})""", ErrorCode.Div0);
        b.IsNumber("=STDEVPA(IF(A1:A7>5,A1:A7))", 2.25);
        b.F("A9", "=1/0");
        b.IsError("=AVERAGEA(A1:A9)", ErrorCode.Div0); b.IsError("=MAXA(A1:A9)", ErrorCode.Div0); b.IsError("=STDEVA(A1:A7,A9)", ErrorCode.Div0);
        b.F("C1", "=AVERAGEA(A1:A7)").F("C2", "=MAXA(A1:A7)").F("C3", """=MAXA({-1,"a"})""");
        b.Calc();
        T.True(b.Usable("C1") && b.Usable("C2") && b.Usable("C3") && !b.Usable("A9"), "their results are usable; an error is not");
    }

    static void MoreStatistics()
    {
        T.Covers("FREQUENCY MODE.MULT PERCENTRANK.EXC PROB COMBINA PERMUTATIONA FACTDOUBLE MULTINOMIAL SERIESSUM");
        var b = Data();
        const ErrorCode num = ErrorCode.Num;

        // ---- FREQUENCY, against the numbers counted here one by one ----
        double[] bins = [60, 70, 75, 80];
        var counted = new double[5];
        foreach (double x in Reference.X)
        {
            int place = 0;
            while (place < 4 && x > bins[place]) place++;
            counted[place]++;
        }
        T.True(counted[0] > 0 && counted[1] > 0 && counted[2] > 0 && counted[3] > 0 && counted[4] > 0, "the bins divide the data");
        for (int i = 0; i < 4; i++) b.Set($"F{i + 1}", bins[i]);
        b.F("H1", "=FREQUENCY(A1:A40,F1:F4)").F("I1", "=FREQUENCY(A:A,F1:F4)").F("J1", "=FREQUENCY(C1:C40,F1:F4)").F("K1", "=FREQUENCY(A1:A40,{60;60;75})").F("L1", "=FREQUENCY(A1:A40,70)");
        b.Calc();
        for (int i = 0; i < 5; i++) { b.Number($"H{i + 1}", counted[i]); b.Number($"I{i + 1}", counted[i]); b.Number($"J{i + 1}", 0); }
        b.Number("K1", counted[0]); b.Number("K2", 0); b.Number("K3", counted[1] + counted[2]); b.Number("K4", counted[3] + counted[4]);
        b.Number("L1", counted[0] + counted[1]); b.Number("L2", 40 - counted[0] - counted[1]); b.Empty("H6"); b.Empty("L3"); b.Empty("K5");
        b.IsNumber("=SUM(FREQUENCY(A1:A40,F1:F4))", 40); b.IsNumber("=INDEX(FREQUENCY(A1:A40,F1:F4),2)", counted[1]); b.IsNumber("=ROWS(FREQUENCY(A1:A40,{60,70,75,80}))", 5);
        b.IsNumber("=INDEX(FREQUENCY(71,F1:F4),3)", 1); b.IsNumber("=SUM(FREQUENCY(A1:D40,F1:F4))", 120);
        // A number equal to a bin belongs to it.
        b.IsNumber("=INDEX(FREQUENCY({1,2,2,3},2),1)", 3); b.IsNumber("=INDEX(FREQUENCY({1,2,2,3},2),2)", 1);
        // Bins out of order, a bin without a number, bins in a block; one value that is not a number; an error among the data.
        b.IsNumber("=SUM(FREQUENCY(A1:A40,{75;60}))", 40); b.IsNumber("=SUM(FREQUENCY(A1:A40,F1:F5))", 40); b.IsNumber("=SUM(FREQUENCY(A1:A40,C1:C2))", 40);
        b.IsNumber("=SUM(FREQUENCY(TRUE,F1:F4))", 0); b.IsNumber("""=SUM(FREQUENCY("71",F1:F4))""", 0); b.IsNumber("=SUM(FREQUENCY(A1:A40,{60,70;75,80}))", 40);
        b.F("E1", "=1/0");
        b.IsError("=SUM(FREQUENCY(A1:E40,F1:F4))", ErrorCode.Div0);

        // ---- MODE.MULT ----
        double[] many = [1, 2, 3, 4, 3, 2, 1, 2, 3, 5, 6, 1];
        for (int i = 0; i < many.Length; i++) b.Set($"N{i + 1}", many[i]);
        b.F("P1", "=MODE.MULT(N1:N12)").F("Q1", "=MODE.MULT(N1:N4,N10:N12)").F("R1", "=MODE.MULT(N4:N12)");
        b.Calc();
        b.Number("P1", 1); b.Number("P2", 2); b.Number("P3", 3); b.Empty("P4");
        b.Number("Q1", 1); b.Empty("Q2");                                           // 1, 2, 3, 4, 5, 6, 1: only 1 stands twice
        // 4, 3, 2, 1, 2, 3, 5, 6, 1: the modes come in the order they first stand in, which is not their order of size.
        b.Number("R1", 3); b.Number("R2", 2); b.Number("R3", 1); b.IsNumber("=SUM(MODE.MULT({3,3,2,2}))", 5); b.IsNumber("=INDEX(MODE.MULT({2,2,3,3}),2)", 3); b.IsNumber("=MODE.MULT(2,2,3)", 2);
        // A block is read row by row.
        b.IsNumber("=SUM(MODE.MULT({1,2;2,1}))", 3); b.IsNumber("=MODE.MULT({1,2;2,3})", 2); b.IsNumber("=SUM(MODE.MULT({1,2,2,1}))", 3); b.IsNumber("=SUM(MODE.MULT({1,2},{1,2}))", 3);
        b.IsError("=MODE.MULT(N1:N4)", ErrorCode.NA); b.IsNumber("=COUNT(MODE.MULT(N1:N12))", 3); b.IsNumber("=MODE.MULT(C1:D40)", R("mode_k"));
        // No number anywhere; text or a logical value written in the formula.
        b.IsError("=MODE.MULT(C1:C40)", ErrorCode.NA); b.IsNumber("=MODE.MULT(1,1,TRUE)", 1); b.IsNumber("""=MODE.MULT("2",2,2)""", 2);
        // MODE and MODE.SNGL give the mode that stands first.
        b.IsNumber("=MODE.SNGL(N1:N12)", 1); b.IsNumber("=MODE(2,2,3,3)", 2); b.IsNumber("=MODE.SNGL(3,3,2,2)", 3); b.IsNumber("=MODE(N4:N12)", 3); b.IsError("=MODE(1,2,3)", ErrorCode.NA);
        b.Set("AC1", 1).Set("AD1", 2).Set("AC2", 1).Set("AD2", 2).Set("AC3", 2).Set("AD3", 3);
        b.IsNumber("=MODE({1,2;1,2})", 1); b.IsNumber("=MODE.SNGL(AC1:AD2)", 1); b.IsNumber("=MODE(5,AC1:AD2)", 1); b.IsNumber("=MODE(INDEX(AC1:AD2,0,0))", 1);
        b.IsNumber("=MODE({1,2,1,2})", 1); b.IsNumber("=MODE(AC1:AC2,AD1:AD2)", 1); b.IsNumber("=MODE({1,2;2,3})", 2); b.IsNumber("=MODE.SNGL(AC1:AD3)", 2);

        // ---- the percent ranks: read between neighbours, cut off (not rounded) at the places asked for ----
        double[] ranked = [1, 2, 3, 6, 6, 6, 7, 8, 9];
        for (int i = 0; i < 9; i++) b.Set($"T{i + 1}", ranked[i]);
        b.IsNumber("=PERCENTRANK.EXC(T1:T9,7)", 0.7); b.IsNumber("=PERCENTRANK.EXC(T1:T9,5.43)", 0.381); b.IsNumber("=PERCENTRANK.EXC(T1:T9,5.43,1)", 0.3);
        b.IsNumber("=PERCENTRANK.EXC(T1:T9,6)", 0.4); b.IsNumber("=PERCENTRANK.EXC(T1:T9,1)", 0.1); b.IsNumber("=PERCENTRANK.EXC(T1:T9,9)", 0.9);
        b.IsNumber("=PERCENTRANK.EXC(T1:T9,8.5,6)", 0.85); b.IsNumber("=PERCENTRANK.EXC(T1:T9,2.999,2)", 0.29); b.IsNumber("=PERCENTRANK.EXC(T1:T9,7,20)", 0.7);
        // A rank that falls exactly on the last place asked for is that rank, though the arithmetic brings the product
        // out a hair below it: 2.9 is 29 hundredths of the way, and 28.999999999999996 is read as 29.
        b.IsNumber("=PERCENTRANK.EXC(T1:T9,2.9,2)", 0.29); b.IsNumber("=PERCENTRANK.EXC(T1:T9,1.4,2)", 0.14); b.IsNumber("=PERCENTRANK.EXC(T1:T9,6.6,2)", 0.66);
        b.IsNumber("=PERCENTRANK.EXC(T1:T9,2.89999999999999,2)", 0.28); b.IsNumber("=PERCENTRANK.EXC(T1:T9,7,300)", 0.7); b.IsNumber("=PERCENTRANK.INC(T1:T9,7,300)", 0.75);
        b.IsError("=PERCENTRANK.EXC(T1:T9,7,1000)", ErrorCode.Div0); b.IsError("=PERCENTRANK.INC(T1:T9,7,1000)", ErrorCode.Div0);
        // A part number of places is cut down: 2.9 places are 2.
        b.IsNumber("=PERCENTRANK.INC(T1:T9,2.999,2.9)", 0.24); b.IsNumber("=PERCENTRANK.EXC(T1:T9,5.43,1.5)", 0.3);
        b.IsError("=PERCENTRANK.EXC(T1:T9,0.5)", ErrorCode.NA); b.IsError("=PERCENTRANK.EXC(T1:T9,9.5)", ErrorCode.NA); b.IsError("=PERCENTRANK.EXC(T1:T9,7,0)", num);
        b.IsError("=PERCENTRANK.EXC(C1:C9,7)", ErrorCode.NA); b.IsNumber("=PERCENTRANK.EXC(T1,1)", 1);
        b.IsNumber("=PERCENTRANK.INC(T1:T9,7)", 0.75); b.IsNumber("=PERCENTRANK.INC(T1:T9,2.999,2)", 0.24); b.IsNumber("=PERCENTRANK(T1:T9,7,20)", 0.75); b.IsNumber("=PERCENTRANK.INC(T1,1)", 1);
        b.IsNumber("=PERCENTRANK.INC(T1:T9,2.5,5)", 0.1875); b.IsNumber("=PERCENTRANK.INC(T1:T9,8.3)", 0.912);
        b.IsError("=PERCENTRANK.INC(T1,2)", ErrorCode.NA); b.IsError("=PERCENTRANK.INC(T1:T9,7,0.5)", num); b.IsError("=PERCENTRANK.INC(C1:C9,7)", ErrorCode.NA);

        // ---- PROB ----
        double[] values = [0, 1, 2, 3], chances = [0.2, 0.3, 0.1, 0.4];
        for (int i = 0; i < 4; i++) { b.Set($"V{i + 1}", values[i]); b.Set($"W{i + 1}", chances[i]); }
        b.IsNumber("=PROB(V1:V4,W1:W4,2)", 0.1); b.IsNear("=PROB(V1:V4,W1:W4,1,3)", 0.8, 1e-15); b.IsNumber("=PROB(V1:V4,W1:W4,5)", 0); b.IsNear("=PROB(V1:V4,W1:W4,0,3)", 1, 1e-15);
        b.IsNear("=PROB({0,1,2,3},{0.2,0.3,0.1,0.4},0.5,2.5)", 0.4, 1e-15); b.IsNumber("=PROB(V1:V4,{0.2;0.3;0.1;0.4},2,2)", 0.1);
        b.IsError("=PROB(V1:V4,W1:W3,2)", ErrorCode.NA); b.IsError("=PROB(V1:V4,{0.2,0.3,0.1,0.5},2)", num); b.IsError("=PROB(V1:V4,{0.2,0.3,1.1,0.4},2)", num);
        b.IsNumber("=PROB(V1:V4,{0.2,0.3,-0.1,0.6},2)", -0.1);                     // as Excel has it: for viewing only (below)
        // Limits the wrong way round, a probability of nothing, the upper limit left empty (it is the lower one then), a total a hair from 1, no number at all.
        b.IsNumber("=PROB(V1:V4,W1:W4,3,1)", 0); b.IsNumber("=PROB(V1:V4,{0.5,0.5,0,0},2)", 0); b.IsNumber("=PROB(V1:V4,W1:W4,1,)", 0.3);
        b.IsError("=PROB(V1:V4,{0.2,0.3,0.1,0.4000001},2)", num); b.IsError("=PROB(C1:C4,W1:W4,2)", ErrorCode.Div0);
        // Values and probabilities go together in order, row by row, whatever the shapes.
        b.IsNumber("=PROB({0,1;2,3},{0.2,0.3;0.1,0.4},2)", 0.1); b.IsNumber("=PROB(V1:V4,{0.2,0.3,0.1,0.4},2)", 0.1); b.IsNumber("=PROB({0,1;2,3},{0.2,0.3,0.1,0.4},2)", 0.1);
        b.IsNumber("=PROB(V1:V4,{0.2,0.3;0.1,0.4},2)", 0.1);

        // ---- counting ----
        b.IsNumber("=COMBINA(4,3)", 20); b.IsNumber("=COMBINA(10,3)", 220); b.IsNumber("=COMBINA(5,5)", 126); b.IsNumber("=COMBINA(4.9,3.9)", 20); b.IsNumber("=COMBINA(5,0)", 1);
        // 13419107273154621529493489587286210498760 ways, rounded once; ordinary arithmetic is one step of rounding out.
        b.IsNumber("=COMBINA(100,50)", 1.341910727315462e40); b.IsError("=COMBINA(1E+15,1E+15)", num);
        b.IsError("=COMBINA(-1,3)", num); b.IsError("=COMBINA(4,-3)", num); b.IsNumber("=COMBINA(2,5)", 6); b.IsError("=COMBINA(0,3)", num); b.IsNumber("=COMBINA(0,0)", 1);
        b.IsNumber("=PERMUTATIONA(3,2)", 9); b.IsNumber("=PERMUTATIONA(2,2)", 4); b.IsNumber("=PERMUTATIONA(7.9,3.9)", 343); b.IsNumber("=PERMUTATIONA(5,0)", 1); b.IsNumber("=PERMUTATIONA(1,1000000)", 1);
        // 7 to the power 50 and 10 to the power 300, each rounded once.
        b.IsNumber("=PERMUTATIONA(7,50)", 1.798465042647412e42); b.IsNumber("=PERMUTATIONA(10,300)", 1e300); b.IsError("=PERMUTATIONA(1E+15,1E+15)", num);
        b.IsError("=PERMUTATIONA(-3,2)", num); b.IsError("=PERMUTATIONA(3,-2)", num); b.IsNumber("=PERMUTATIONA(0,2)", 0); b.IsNumber("=PERMUTATIONA(0,0)", 1); b.IsError("=PERMUTATIONA(10,400)", num);
        b.IsNumber("=FACTDOUBLE(6)", 48); b.IsNumber("=FACTDOUBLE(7)", 105); b.IsNumber("=FACTDOUBLE(0)", 1); b.IsNumber("=FACTDOUBLE(1)", 1); b.IsNumber("=FACTDOUBLE(7.9)", 105);
        // The exact products, each rounded once.
        b.IsNumber("=FACTDOUBLE(30)", 42849873690624000d); b.IsNumber("=FACTDOUBLE(31)", 1.9189878396251062e17); b.IsNumber("=FACTDOUBLE(101)", 2.7526460611482366e80); b.IsNumber("=FACTDOUBLE(300)", 8.154414069380594e307);
        b.IsError("=FACTDOUBLE(-2)", num); b.IsNumber("=FACTDOUBLE(-1)", 1); b.IsNumber("=FACTDOUBLE(-0.5)", 1); b.IsError("=FACTDOUBLE(301)", num); b.IsError("=FACTDOUBLE(400)", num);
        b.IsNumber("=MULTINOMIAL(2,3,4)", 1260); b.IsNumber("=MULTINOMIAL(V2:V4)", 60); b.IsNumber("=MULTINOMIAL(5)", 1); b.IsNumber("=MULTINOMIAL(2.9,3.9,4.9)", 1260); b.IsNumber("=MULTINOMIAL(V1:V4,2)", 1680);
        b.IsNumber("=MULTINOMIAL(60,50,40)", 2.7669328590664336e68); b.IsNumber("=MULTINOMIAL(30,40,50,45)", 6.888436372644153e94); b.IsNumber("=MULTINOMIAL(85,85)", 9.144841845131556e49); b.IsNumber("=MULTINOMIAL(170)", 1); b.IsNumber("=MULTINOMIAL(V1:V6)", 60);
        b.IsError("=MULTINOMIAL(2,-3)", num); b.IsError("=MULTINOMIAL(2,TRUE)", ErrorCode.Value); b.IsError("=MULTINOMIAL(C1:C3)", ErrorCode.Value); b.IsError("=MULTINOMIAL(100,100)", num); b.IsNumber("""=MULTINOMIAL("2",3)""", 10);

        // ---- SERIESSUM: the start of the series for the cosine, and plain cases worked by hand ----
        b.Set("Y1", 1).Set("Y2", -1.0 / 2).Set("Y3", 1.0 / 24).Set("Y4", -1.0 / 720);
        double q = Math.PI / 4, cosine = 1 - q * q / 2 + q * q * q * q / 24 - q * q * q * q * q * q / 720;
        b.IsNear("=SERIESSUM(PI()/4,0,2,Y1:Y4)", cosine, 1e-15); b.IsNumber("=SERIESSUM(2,1,1,{1,2,3})", 34); b.IsNumber("=SERIESSUM(0,1,1,{1,2,3})", 0);
        b.IsNumber("=SERIESSUM(-2,0,1,{1,1,1})", 3); b.IsNumber("=SERIESSUM(3,2,0,5)", 45); b.IsNumber("=SERIESSUM(4,0.5,1,{1,1})", 10);
        // Nothing to the power of nothing; a negative number to a power that is not whole (Excel's 0, for viewing only); empty cells among the coefficients are 0.
        b.IsError("=SERIESSUM(0,0,1,{1,2})", num); b.IsNumber("=SERIESSUM(-2,0.5,1,{1,2})", 0); b.IsNear("=SERIESSUM(2,0,1,Y1:Y6)", 1 - 1 + 4.0 / 24 - 8.0 / 720, 1e-15);
        b.IsNumber("=SERIESSUM(2,0,1,{1,2;3,4})", 49); b.IsNumber("=SERIESSUM(2,0,1,{1;2;3})", 17);
        b.IsError("=SERIESSUM(2,0,1,C1:C2)", ErrorCode.Value); b.IsError("""=SERIESSUM("a",0,1,Y1:Y4)""", ErrorCode.Value); b.IsError("=SERIESSUM(2,0,1,{1,TRUE})", ErrorCode.Value);

        b.F("AA1", "=PROB(V1:V4,W1:W4,1,3)").F("AA2", "=COMBINA(0,0)").F("AA3", "=MULTINOMIAL(2,3,4)").F("AA4", "=MODE(N4:N12)");
        b.F("AA5", "=PROB(V1:V4,{0.2,0.3,-0.1,0.6},2)").F("AA6", "=SERIESSUM(-2,0.5,1,{1,2})");
        b.Calc();
        foreach (string at in (string[])["AA1", "AA2", "AA3", "AA4", "H3", "P2", "R1", "R3"]) T.True(b.Usable(at), at + " is usable");
        T.True(!b.Usable("AA5") && !b.Usable("AA6"), "a chance below nothing and a root of a negative number are for viewing only");
    }

    static System.Numerics.BigInteger Ways(int n, int k)
    {
        System.Numerics.BigInteger ways = 1;
        for (int i = 1; i <= k; i++) ways = ways * (n - k + i) / i;
        return ways;
    }

    /// <summary>The inverse of the Hilbert matrix of this size: whole numbers, known exactly, and exactly held up to size 12.</summary>
    static double[,] InverseHilbert(int n)
    {
        var m = new double[n, n];
        for (int i = 1; i <= n; i++)
            for (int j = 1; j <= n; j++)
            {
                var between = Ways(i + j - 2, i - 1);
                var entry = (i + j - 1) * Ways(n + i - 1, n - j) * Ways(n + j - 1, n - i) * between * between;
                m[i - 1, j - 1] = (double)((i + j) % 2 == 0 ? entry : -entry);
            }
        return m;
    }

    static void Matrices()
    {
        T.Covers("MMULT MINVERSE MDETERM MUNIT");
        var b = new Book();
        const ErrorCode ask = ErrorCode.Unsupported;
        double[] first = [4, -2, 1.5, 3, 6.25, -1, 0.5, 2, 5], second = [1.5, -2, 0.25, 4, 3, -1.5];
        for (int i = 0; i < 9; i++) b.Set($"{(char)('A' + i % 3)}{i / 3 + 1}", first[i]);
        for (int i = 0; i < 6; i++) b.Set($"{(char)('E' + i % 2)}{i / 2 + 1}", second[i]);
        // Five by five: the first 25 of R's x, row after row, with 100 added down the diagonal.
        for (int i = 0; i < 25; i++) b.Set($"{(char)('A' + i % 5)}{i / 5 + 10}", Reference.X[i] + (i % 5 == i / 5 ? 100 : 0));
        b.F("H1", "=MMULT(A1:C3,E1:F3)").F("K1", "=MINVERSE(A1:C3)").F("O1", "=MUNIT(3)").F("H6", "=MMULT(A1:C3,MINVERSE(A1:C3))");
        b.Calc();
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 2; j++) b.Near($"{(char)('H' + j)}{i + 1}", R($"mmult_{i + 1}{j + 1}"), 1e-14);
            for (int j = 0; j < 3; j++)
            {
                b.Near($"{(char)('K' + j)}{i + 1}", R($"minv_{i + 1}{j + 1}"), 1e-13);
                b.Number($"{(char)('O' + j)}{i + 1}", i == j ? 1 : 0);
                b.Near($"{(char)('H' + j)}{i + 6}", i == j ? 1 : 0, 1e-14);
            }
        }
        b.Empty("J1"); b.Empty("H4"); b.Empty("N1"); b.Empty("K4"); b.Empty("R1"); b.Empty("O4");
        b.IsNear("=MDETERM(A1:C3)", R("mdet"), 1e-13); b.IsNear("=MDETERM(A10:E14)", R("mdet5"), 1e-13);
        b.IsNear("=INDEX(MINVERSE(A10:E14),1,1)", R("minv5_11"), 1e-13); b.IsNear("=INDEX(MINVERSE(A10:E14),3,5)", R("minv5_35"), 1e-12);
        b.IsNear("=INDEX(MINVERSE(A10:E14),5,2)", R("minv5_52"), 1e-12); b.IsNear("=SUM(MINVERSE(A10:E14))", R("minv5_sum"), 1e-12);
        b.IsNumber("=MDETERM(7)", 7); b.IsNumber("=MINVERSE(4)", 0.25); b.IsNumber("=MDETERM({3,6;1,1})", -3); b.IsNumber("=MDETERM({1,2;3,4})", -2); b.IsNumber("=SUM(MUNIT(4))", 4); b.IsNumber("=MUNIT(1)", 1);
        b.IsNumber("=INDEX(MINVERSE({1,2;3,4}),1,1)", -2); b.IsNumber("=INDEX(MINVERSE({1,2;3,4}),2,1)", 1.5); b.IsNumber("=INDEX(MINVERSE({1,2;3,4}),2,2)", -0.5);
        b.IsNumber("=SUM(MMULT({1,2;3,4},{5;6}))", 56); b.IsNumber("=INDEX(MMULT({1,2,3},{4;5;6}),1,1)", 32); b.IsNumber("=ROWS(MMULT(E1:F3,{1,2,3;4,5,6}))", 3); b.IsNumber("=MMULT(2,3)", 6);
        b.IsNumber("=MDETERM(MUNIT(100))", 1);
        // The largest number left in a column is the pivot: with 1E-40 for a pivot the 1 beside it would be lost.
        b.IsNumber("=INDEX(MINVERSE({1E-40,1;1,1}),1,1)", -1); b.IsNumber("=MDETERM({1E-40,1;1,1})", -1);
        // Shapes that do not fit; cells without numbers.
        b.IsError("=MMULT(A1:C3,E1:F2)", ErrorCode.Value); b.IsError("=MINVERSE(A1:C2)", ErrorCode.Value); b.IsError("=MDETERM(A1:B3)", ErrorCode.Value); b.IsError("=MUNIT(0)", ErrorCode.Value);
        b.IsError("=MUNIT(-1)", ErrorCode.Value); b.IsError("=MDETERM(A1:D4)", ErrorCode.Value); b.IsError("=MMULT(A1:C4,E1:F3)", ErrorCode.Value); b.IsError("""=MINVERSE({1,"a";2,3})""", ErrorCode.Value);
        b.IsError("=MDETERM(TRUE)", ErrorCode.Value); b.IsError("=MMULT({1,2},{TRUE;4})", ErrorCode.Value);
        // A row or a column of nothing: no inverse, and a determinant of nothing, whatever the arithmetic.
        b.IsNumber("=MDETERM({0,0;0,0})", 0); b.IsError("=MINVERSE(0)", ErrorCode.Num); b.IsNumber("=MDETERM({1,0;0,0})", 0); b.IsError("=SUM(MINVERSE({1,0;2,0}))", ErrorCode.Num);
        b.IsNumber("=MDETERM({1,2,3;0,0,0;4,5,6})", 0);
        // Singular or all but singular in any other way, and whatever would turn on the last figures: not calculated.
        // Ordinary arithmetic gives 6.66E-16 for the determinant of the third of these, which is 0.
        b.IsError("=MDETERM({1,2;2,4})", ask); b.IsError("=SUM(MINVERSE({1,2;2,4}))", ask); b.IsError("=MDETERM({1,2,3;4,5,6;7,8,9})", ask); b.IsError("=SUM(MINVERSE({1,2,3;4,5,6;7,8,9}))", ask);
        b.IsError("=MDETERM({1,1;1,1.0000000000001})", ask);
        // A size that is not whole, a matrix too large to take apart here, a product beyond the largest number, an error in a cell.
        b.IsNumber("=SUM(MUNIT(2.9))", 2); b.IsError("=MDETERM(MUNIT(257))", ask); b.IsError("=SUM(MMULT({1E+200,1E+200},{1E+200;1E+200}))", ErrorCode.Num);
        b.F("A20", "=1/0").Set("B20", 1).Set("A21", 1).Set("B21", 1);
        b.IsError("=MDETERM(A20:B21)", ErrorCode.Div0); b.IsError("=SUM(MMULT(A20:B21,A20:B21))", ErrorCode.Div0); b.IsError("=SUM(MINVERSE(A20:B21))", ErrorCode.Div0);
        b.F("T1", "=MMULT(A1:C3,E1:F3)").F("T5", "=MDETERM({1,2,3;4,5,6;7,8,9})").F("T6", "=MDETERM(A1:C3)");
        b.Calc();
        T.True(b.Usable("T1") && b.Usable("U3") && !b.Usable("T5") && b.Usable("T6"), "the products are usable; a determinant that is not calculated is not");

        // The inverse of the Hilbert matrix of size 8 is whole numbers up to 4,249,941,696, and its own inverse is
        // 1 over row + column - 1. Its condition number is 3.4E+10: ordinary arithmetic gets six figures of the
        // inverse right. Here each element is right to the last figure, and so is the determinant.
        var h = new Book();
        double[,] eight = InverseHilbert(8);
        T.True(eight[5, 5] == 4249941696d && eight[0, 0] == 64 && eight[0, 1] == -2016 && eight[7, 7] == 176679360, "the matrix is the one meant");
        for (int i = 0; i < 8; i++)
            for (int j = 0; j < 8; j++) h.Set($"{(char)('A' + j)}{i + 1}", eight[i, j]);
        h.F("K1", "=MINVERSE(A1:H8)").F("K10", "=MDETERM(A1:H8)").F("K12", "=MMULT(A1:H8,K1:R8)");
        h.Calc();
        for (int i = 0; i < 8; i++)
            for (int j = 0; j < 8; j++)
            {
                h.Near($"{(char)('K' + j)}{i + 1}", 1.0 / (i + j + 1), 2.3e-16);
                // MMULT gives the exact total of its products. (It is the unit matrix to nine figures: the elements of the
                // inverse, as a worksheet holds them, cost the rest. Added in ordinary arithmetic it was seven.)
                double sum = Exactly.Products(Enumerable.Range(0, 8).Select(step => (eight[i, step], h.V($"{(char)('K' + j)}{step + 1}").Number)));
                h.Number($"{(char)('K' + j)}{i + 12}", sum);
                T.True(Math.Abs(sum - (i == j ? 1 : 0)) < 1e-6, "and near the unit matrix");
            }
        h.Near("K10", 365356847125734485878112256000000d, 2.3e-16);
        T.True(h.Usable("K1") && h.Usable("R8") && h.Usable("K10"), "and may be used");
        // Size 10 has a condition number of 3.5E+13: beyond what is answered.
        var t = new Book();
        double[,] ten = InverseHilbert(10);
        for (int i = 0; i < 10; i++)
            for (int j = 0; j < 10; j++) t.Set($"{(char)('A' + j)}{i + 1}", ten[i, j]);
        t.IsError("=MDETERM(A1:J10)", ask); t.IsError("=SUM(MINVERSE(A1:J10))", ask);

        // Pivots whose product leaves the range of a double part of the way and comes back: forty of 2^-27 and then
        // forty of 2^10 down the diagonal. The determinant is 2^-680 exactly.
        var d = new Book();
        for (int i = 0; i < 80; i++)
            for (int j = 0; j < 80; j++) d.S.SetNumber(i, j, i != j ? 0 : i < 40 ? Math.ScaleB(1, -27) : 1024);
        d.IsNumber("=MDETERM(A1:CB80)", Math.ScaleB(1, -680));
        d.IsNumber("=INDEX(MINVERSE(A1:CB80),40,40)", Math.ScaleB(1, 27)); d.IsNumber("=INDEX(MINVERSE(A1:CB80),41,41)", Math.ScaleB(1, -10));

        // Numbers of any size; an answer beyond the largest number is not given.
        b.IsNumber("=MDETERM({1E-120,0;0,1E-120})", 1e-240); b.IsNumber("=MDETERM({1E+120,1;1,1E+120})", 1e240); b.IsNumber("=SUM(MINVERSE({1E+120,1;1,1E+120}))", 2e-120);
        b.IsNumber("=MDETERM({1E-90,0;0,1E-90})", 1e-90 * 1e-90); b.IsNumber("=MDETERM({1E+90,0;0,1E+90})", 1e90 * 1e90); b.IsError("=MDETERM({1E+200,0;0,1E+200})", ask); b.IsNumber("=MDETERM({1E-200,0;0,1E-200})", 0);

        // The largest matrix that is taken apart: 256 rows, 2 down the diagonal and -1 beside it. Its inverse is known:
        // the smaller of row and column, times 257 less the larger, over 257. Its determinant is 257.
        var big = new Book();
        const int size = 256;
        for (int i = 0; i < size; i++)
            for (int j = 0; j < size; j++) big.S.SetNumber(i, j, i == j ? 2 : Math.Abs(i - j) == 1 ? -1 : 0);
        big.F("A300", "=MINVERSE(A1:IV256)").F("A600", "=MDETERM(A1:IV256)");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        big.Calc();
        long taken = clock.ElapsedMilliseconds;
        double worst = 0;
        for (int i = 0; i < size; i++)
            for (int j = 0; j < size; j++)
            {
                Value v = big.S.GetValue(299 + i, j);
                double expected = (Math.Min(i, j) + 1.0) * (size - Math.Max(i, j)) / (size + 1);
                worst = Math.Max(worst, v.IsNumber ? Math.Abs(v.Number - expected) / expected : double.PositiveInfinity);
            }
        T.True(worst <= 2.3e-16, $"every element of the inverse of 256 rows is right to the last figure (the worst is {worst:E1} of its size out)");
        big.Number("A600", 257);
        T.True(taken < 20000, $"a matrix of 256 rows is inverted, and its determinant found, in {taken} ms");
        if (Environment.GetEnvironmentVariable("FORMULA_SHOW_EACH") == "1") T.Note($"a matrix of 256 rows: its inverse and its determinant in {taken} ms");
    }

    static void Lines()
    {
        T.Covers("LINEST LOGEST TREND GROWTH");
        var b = Data();
        const ErrorCode ask = ErrorCode.Unsupported;
        const double near = 1e-12;
        // x and k side by side in F and G; three new points in N and O; a variable that is a combination of x in W and X; one that does not vary in Y.
        double meanY = 0;
        for (int i = 0; i < 40; i++)
        {
            b.Set($"F{i + 1}", Reference.X[i]); b.Set($"G{i + 1}", Reference.K[i]);
            b.Set($"W{i + 1}", Reference.X[i]); b.Set($"X{i + 1}", 2 * Reference.X[i] + 1); b.Set($"Y{i + 1}", 5);
            // y and x again as blocks of twenty rows and two columns, row after row.
            b.Set($"{(i % 2 == 0 ? "AE" : "AF")}{i / 2 + 1}", Reference.Y[i]); b.Set($"{(i % 2 == 0 ? "AH" : "AI")}{i / 2 + 1}", Reference.X[i]);
            meanY += Reference.Y[i] / 40;
        }
        double[] newX = [60, 72.5, 90], newK = [1, 3, 5];
        for (int i = 0; i < 3; i++) { b.Set($"N{i + 1}", newX[i]); b.Set($"O{i + 1}", newK[i]); }

        // ---- one variable ----
        string one = "LINEST(B1:B40,A1:A40,TRUE,TRUE)";
        b.IsNear("=INDEX(LINEST(B1:B40,A1:A40),1,1)", R("lin_m"), near); b.IsNear("=INDEX(LINEST(B1:B40,A1:A40),1,2)", R("lin_b"), near);
        b.IsNear($"=INDEX({one},2,1)", R("lin_se_m"), near); b.IsNear($"=INDEX({one},2,2)", R("lin_se_b"), near); b.IsNear($"=INDEX({one},3,1)", R("lin_r2"), near);
        b.IsNear($"=INDEX({one},3,2)", R("lin_sey"), near); b.IsNear($"=INDEX({one},4,1)", R("lin_f"), near); b.IsNumber($"=INDEX({one},4,2)", R("lin_df"));
        b.IsNear($"=INDEX({one},5,1)", R("lin_ssreg"), near); b.IsNear($"=INDEX({one},5,2)", R("lin_ssresid"), near);
        b.IsNumber("=ROWS(LINEST(B1:B40,A1:A40))", 1); b.IsNumber("=COLUMNS(LINEST(B1:B40,A1:A40))", 2); b.IsNumber($"=ROWS({one})", 5);
        // Without x the variable is 1, 2, 3 and so on; an argument left empty between commas takes its usual value.
        b.IsNear("=INDEX(LINEST(B1:B40),1,1)", R("lin_seq_m"), near); b.IsNear("=INDEX(LINEST(B1:B40),1,2)", R("lin_seq_b"), near);
        b.IsNear("=INDEX(LINEST(B1:B40,,TRUE),1,1)", R("lin_seq_m"), near); b.IsNear("=INDEX(LINEST(B1:B40,A1:A40,,TRUE),3,1)", R("lin_r2"), near);
        // SLOPE and INTERCEPT are the same line.
        b.IsNear("=INDEX(LINEST(B1:B40,A1:A40),1,1)/SLOPE(B1:B40,A1:A40)", 1, near); b.IsNear("=INDEX(LINEST(B1:B40,A1:A40),1,2)/INTERCEPT(B1:B40,A1:A40)", 1, near);
        // y and x as blocks of one shape are one variable, cell beside cell.
        b.IsNear("=INDEX(LINEST(AE1:AF20,AH1:AI20),1,1)", R("lin_m"), near); b.IsNear("=INDEX(LINEST(AE1:AF20,AH1:AI20),1,2)", R("lin_b"), near);
        b.IsNear("=INDEX(TREND(AE1:AF20,AH1:AI20),20,2)", R("trend1_fit_40"), near); b.IsNumber("=COLUMNS(TREND(AE1:AF20,AH1:AI20))", 2);

        // ---- two variables, with and without the constant; fitted values; the curve through the logarithms ----
        b.F("Q1", "=LINEST(B1:B40,F1:G40,TRUE,TRUE)").F("Q8", "=LINEST(B1:B40,F1:G40,FALSE,TRUE)").F("Q15", "=TREND(B1:B40,F1:G40,N1:O3)").F("U15", "=GROWTH(B1:B40,F1:G40,N1:O3)");
        b.F("Q20", "=LOGEST(B1:B40,F1:G40,TRUE,TRUE)").F("U20", "=LOGEST(B1:B40,A1:A40,FALSE)");
        b.Calc();
        string[][] keys =
        [
            ["lin2_mk", "lin2_mx", "lin2_b"], ["lin2_se_mk", "lin2_se_mx", "lin2_se_b"], ["lin2_r2", "lin2_sey", ""], ["lin2_f", "lin2_df", ""], ["lin2_ssreg", "lin2_ssresid", ""],
        ];
        for (int r = 0; r < 5; r++)
            for (int c = 0; c < 3; c++)
            {
                string at = $"{(char)('Q' + c)}{r + 1}";
                if (keys[r][c] == "") b.Error(at, ErrorCode.NA); else b.Near(at, R(keys[r][c]), near);
            }
        b.Empty("T1"); b.Empty("Q6");
        b.Near("Q8", R("lin0_mk"), near); b.Near("R8", R("lin0_mx"), near); b.Number("S8", 0); b.Near("Q9", R("lin0_se_mk"), near); b.Near("R9", R("lin0_se_mx"), near); b.Error("S9", ErrorCode.NA);
        b.Near("Q10", R("lin0_r2"), near); b.Near("R10", R("lin0_sey"), near); b.Near("Q11", R("lin0_f"), near); b.Number("R11", R("lin0_df")); b.Near("Q12", R("lin0_ssreg"), near); b.Near("R12", R("lin0_ssresid"), near);
        b.Near("Q15", R("trend_1"), near); b.Near("Q16", R("trend_2"), near); b.Near("Q17", R("trend_3"), near); b.Empty("Q18"); b.Empty("R15");
        b.Near("U15", R("growth_1"), near); b.Near("U17", R("growth_3"), near);
        b.Near("Q20", R("log_mk"), near); b.Near("R20", R("log_mx"), near); b.Near("S20", R("log_b"), near); b.Near("R21", R("log_se_mx"), near);
        b.Near("Q22", R("log_r2"), near); b.Near("R22", R("log_sey"), near); b.Near("Q23", R("log_f"), near);
        b.Near("U20", R("log0_m"), near); b.Number("V20", 1);
        b.IsNear("=INDEX(TREND(B1:B40,F1:G40),1)", R("trend_fit_1"), near); b.IsNear("=INDEX(TREND(B1:B40,F1:G40),40)", R("trend_fit_40"), near);
        b.IsNear("=INDEX(TREND(B1:B40,A1:A40,N1:N3),1)", R("trend1_1"), near); b.IsNear("=INDEX(TREND(B1:B40,A1:A40,N1:N3),3)", R("trend1_3"), near);
        b.IsNear("=TREND(B1:B40,A1:A40,60)", R("trend1_1"), near); b.IsNear("=INDEX(TREND(B1:B40,F1:G40,N1:O3,FALSE),2)", R("trend0_2"), near);
        b.IsNear("=INDEX(GROWTH(B1:B40,F1:G40),7)", R("growth_fit_7"), near); b.IsNumber("=COLUMNS(TREND(B1:B40,A1:A40,N1:O3))", 2); b.IsNumber("=ROWS(TREND(B1:B40,F1:G40))", 40);
        b.IsNear("=TREND(B1:B40,A1:A40,60)/FORECAST(60,B1:B40,A1:A40)", 1, near);
        // y in a row: each row of x is a variable.
        b.IsNear("=INDEX(LINEST(TRANSPOSE(B1:B40),TRANSPOSE(F1:G40)),1,2)", R("lin2_mx"), near);
        b.IsNear("=INDEX(TREND(TRANSPOSE(B1:B40),TRANSPOSE(F1:G40),TRANSPOSE(N1:O3)),1,2)", R("trend_2"), near);

        // ---- a line that fits exactly: y = 5 + 3t + 0.5t^2 for t from 10000 to 10020, fitted on t and its square ----
        // The two variables all but repeat each other. In ordinary arithmetic the constant comes out as 4.999998 or
        // 4.98 (R); here each number is right to the last figure.
        for (int i = 0; i <= 20; i++)
        {
            double at = 10000 + i;
            b.Set($"AK{i + 1}", at); b.Set($"AL{i + 1}", at * at); b.Set($"AM{i + 1}", 5 + 3 * at + 0.5 * at * at);
        }
        b.F("AO1", "=LINEST(AM1:AM21,AK1:AL21)").F("AO3", "=TREND(AM1:AM21,AK1:AL21,{10030,100600900})");
        b.Calc();
        b.Near("AO1", 0.5, 1e-15); b.Near("AP1", 3, 1e-15); b.Near("AQ1", 5, 1e-15); b.Near("AO3", 5 + 3 * 10030.0 + 0.5 * 10030.0 * 10030.0, 1e-15);
        T.True(b.Usable("AO1") && b.Usable("AQ1") && b.Usable("AO3"), "and may be used");
        // Among its statistics is one that is something over nothing, and the block has empty corners.
        b.IsError("=SUM(LINEST(AM1:AM21,AK1:AL21,TRUE,TRUE))", ErrorCode.NA); b.IsError("=SUM(LINEST(X1:X40,W1:W40,TRUE,TRUE))", ErrorCode.Num); b.IsError("=SUM(LINEST(Y1:Y40,A1:A40,TRUE,TRUE))", ErrorCode.Num);
        b.IsNear("=INDEX(LINEST(X1:X40,W1:W40),1,1)", 2, 1e-13); b.IsNear("=INDEX(LINEST(X1:X40,W1:W40),1,2)", 1, 1e-11);
        b.IsNumber("=INDEX(LINEST(Y1:Y40,A1:A40),1,1)", 0); b.IsNumber("=INDEX(LINEST(Y1:Y40,A1:A40),1,2)", 5);

        // ---- what does not fit ----
        b.IsError("=LINEST(B1:B40,A1:A39)", ErrorCode.Ref); b.IsError("=LINEST(B1:B40,F1:G39)", ErrorCode.Ref); b.IsError("=TREND(B1:B40,A1:A39)", ErrorCode.Ref);
        b.IsError("=LINEST(C1:C40,A1:A40)", ErrorCode.Value); b.IsError("=LINEST(B1:B40,C1:C40)", ErrorCode.Value); b.IsError("=TREND(B1:B40,A1:A40,C1:C3)", ErrorCode.Value);
        b.IsError("=LINEST(B1:B41,A1:A41)", ErrorCode.Value); b.IsError("""=LINEST(B1:B40,A1:A40,"yes")""", ErrorCode.Value);
        b.Set("AA1", 1).Set("AA2", -2).Set("AA3", 3);
        b.IsError("=LOGEST(AA1:AA3,A1:A3)", ErrorCode.Num); b.IsError("=GROWTH(AA1:AA3,A1:A3)", ErrorCode.Num);
        // y as a block with x of another shape, a column of y beside a row of x, new x that do not have a column for each
        // variable. A block of y with no x is one series, row by row, on 1, 2, 3 and so on (lm of R).
        b.IsError("=SUM(LINEST(A1:B40,F1:F40))", ErrorCode.Ref); b.IsNear("=SUM(LINEST(A1:B40))", 122.21342592592585, 1e-14); b.IsError("=SUM(LINEST(B1:B40,TRANSPOSE(A1:A40)))", ErrorCode.Ref);
        b.IsError("=SUM(TREND(B1:B40,F1:G40,N1:N3))", ErrorCode.Ref); b.IsError("=SUM(TREND(B1:B40,F1:G40,TRANSPOSE(N1:O3)))", ErrorCode.Ref);
        // A variable that is a combination of another, too few observations: not calculated.
        b.IsError("=SUM(LINEST(B1:B40,W1:X40))", ask); b.IsError("=SUM(TREND(B1:B40,W1:X40))", ask); b.IsError("=SUM(LINEST(B1:B2,F1:G2))", ask);
        // One that does not vary beside a constant has the slope 0; one observation gives itself; statistics with no observation to spare.
        b.IsNear("=SUM(LINEST(B1:B40,Y1:Y40))", meanY, near); b.IsNumber("=INDEX(LINEST(B1:B40,Y1:Y40),1,1)", 0); b.IsNumber("=SUM(LINEST(B1,A1))", Reference.Y[0]);
        b.IsNear("=SUM(LINEST(B1,A1,FALSE))", Reference.Y[0] / Reference.X[0], 1e-15); b.IsError("=SUM(LINEST(B1:B3,F1:G3,TRUE,TRUE))", ErrorCode.NA); b.IsError("=SUM(LINEST(B1:B2,A1:A2,TRUE,TRUE))", ErrorCode.Num);
        // Without a constant a variable that does not vary is a variable like any other: the line through nothing.
        b.IsNear("=INDEX(LINEST(B1:B40,Y1:Y40,FALSE),1,1)", meanY / 5, near);
        // Two points give their line exactly.
        b.IsNear("=INDEX(LINEST(B1:B2,A1:A2),1,1)", (Reference.Y[1] - Reference.Y[0]) / (Reference.X[1] - Reference.X[0]), near);
        b.F("AS1", "=1/0");
        b.IsError("=SUM(LINEST(B1:B40,AS1:AS40))", ErrorCode.Value);
        // Numbers of any size, in units of their own; numbers of one list that lie too far apart for one unit are not calculated.
        b.IsNear("=INDEX(LINEST({1E-220;2E-220;4E-220},{1;2;3}),1)", 1.5e-220, 1e-15); b.IsNear("=INDEX(LINEST({1;2;4},{1E+220;2E+220;3E+220}),1)", 1.5e-220, 1e-15); b.IsNear("=SUM(TREND({1;2;4},{1E+220;2E+220;3E+220}))", 7, 1e-15);
        b.IsNear("=INDEX(LINEST({1E-150;2E-150;4E-150},{1E+150;2E+150;3E+150},TRUE,TRUE),2,1)", 2.886751345948129e-301, 1e-14); b.IsNear("=INDEX(LINEST({1;2;4},{1E+220;2E+220;3E+220},TRUE,TRUE),3,1)", 27.0 / 28, 1e-15);
        b.IsError("=SUM(LINEST({1E-220;2E+220;4E-220},{1;2;3}))", ask); b.IsError("=TREND({1;2;4},{1E+220;2E+220;3E+220},1E-220)", ask);
        b.IsNear("=INDEX(LINEST({1E-90;2E-90;4E-90},{1;2;3}),1,1)", 1.5e-90, 1e-15); b.IsNear("=INDEX(LINEST({1;2;4},{1E+90;2E+90;3E+90}),1,1)", 1.5e-90, 1e-15);

        b.F("AC1", "=LINEST(B1:B40,W1:X40)");
        b.Calc();
        T.True(b.Usable("Q1") && b.Usable("S2") && b.Usable("Q17") && b.Usable("U15") && !b.Usable("AC1"), "the fits are usable; one that is not calculated is not");
        LinesThatNoCellHolds();
    }

    /// <summary>
    /// Data that lie on a line exactly but for the rounding of the cells: 0.1 and 0.3 cannot be held exactly. The fit is
    /// exact, as one of whole numbers is. The last block is NIST's Wampler 2 (y = 1 + x/10 + (x/10)^2 + ... + (x/10)^5),
    /// certified with standard errors of 0 and an r squared of 1: https://www.itl.nist.gov/div898/strd/lls/data/Wampler2.shtml
    /// </summary>
    static void LinesThatNoCellHolds()
    {
        const ErrorCode ask = ErrorCode.Unsupported;
        var b = new Book();
        for (int i = 1; i <= 10; i++)
        {
            decimal x = i;
            b.Set($"A{i}", i); b.Set($"B{i}", (double)(x / 10)); b.Set($"C{i}", (double)(32 + 1.8m * x)); b.Set($"D{i}", 3.0 * Math.Pow(2, i));
            b.Set($"E{i}", (double)(x / 10 * (1 + (i % 2 == 0 ? 1e-13m : -1e-13m)))); b.Set($"F{i}", (double)(x / 10 * (1 + (i % 2 == 0 ? 1e-9m : -1e-9m))));
        }
        for (int i = 0; i <= 20; i++)
        {
            decimal x = i, p = 1, y = 0;
            for (int k = 0; k <= 5; k++, p *= x / 10) y += p;
            b.Set($"L{i + 1}", (double)y);
            for (int k = 1; k <= 5; k++) b.Set($"{"MNOPQ"[k - 1]}{i + 1}", Math.Pow(i, k));
        }
        void Exact(string fit, int errors, double tolerance, params double[] coefficients)
        {
            for (int c = 1; c <= coefficients.Length; c++) b.IsNear($"=INDEX({fit},1,{c})", coefficients[c - 1], tolerance);
            for (int c = 1; c <= errors; c++) b.IsNumber($"=INDEX({fit},2,{c})", 0);
            b.IsNumber($"=INDEX({fit},3,1)", 1); b.IsNumber($"=INDEX({fit},3,2)", 0); b.IsError($"=INDEX({fit},4,1)", ErrorCode.Num); b.IsNumber($"=INDEX({fit},5,2)", 0);
        }
        Exact("LINEST(B1:B10,A1:A10,TRUE,TRUE)", 2, 1e-14, 0.1);
        Exact("LINEST(B1:B10,A1:A10,FALSE,TRUE)", 1, 1e-14, 0.1);
        Exact("LINEST(C1:C10,A1:A10,TRUE,TRUE)", 2, 1e-14, 1.8, 32);
        Exact("LINEST(TRANSPOSE(C1:C10),TRANSPOSE(A1:A10),TRUE,TRUE)", 2, 1e-14, 1.8, 32);
        Exact("LOGEST(D1:D10,A1:A10,TRUE,TRUE)", 2, 1e-14, 2, 3);
        // The best that can be had of cells: the last figures of the coefficients come from the rounding of y.
        Exact("LINEST(L1:L21,M1:Q21,TRUE,TRUE)", 6, 1e-13, 0.00001, 0.0001, 0.001, 0.01, 0.1, 1);
        b.IsNear("=INDEX(LINEST(L1:L21,M1:Q21,TRUE,TRUE),5,1)", 6602.91858365167, 1e-14); b.IsNumber("=INDEX(LINEST(L1:L21,M1:Q21,TRUE,TRUE),4,2)", 15);
        // More than rounding can leave, but too little to be sure of: not calculated. More than that: calculated.
        b.IsError("=INDEX(LINEST(E1:E10,A1:A10,TRUE,TRUE),2,1)", ask); b.IsNear("=INDEX(LINEST(E1:E10,A1:A10),1,1)", 0.1, 1e-12);
        b.IsNear("=INDEX(LINEST(F1:F10,A1:A10,TRUE,TRUE),2,1)", 7.5210e-11, 1e-4);
        // An exact fit stays for viewing only: Excel shows what its own rounding leaves.
        b.F("S1", "=LINEST(C1:C10,A1:A10,TRUE,TRUE)").F("V1", "=LINEST(C1:C10,A1:A10)"); b.Calc();
        T.True(!b.Usable("S1") && b.Usable("V1"), "with the statistics for viewing only, without them for use");
        b.F("Y1", "=IFERROR(INDEX(S1#,3,2),9)").F("Y2", "=IFERROR(INDEX(S1#,5,2),9)"); b.Calc();
        T.True(!b.Usable("T3") && !b.Usable("T5") && !b.Usable("Y1") && !b.Usable("Y2"),
            "a zero from a rounded fit is for viewing even through a spill and IFERROR");

        // A large point must not hide a real discrepancy among much smaller ones.
        var cases = new Book();
        double[] xx = [0, 0, 1e15], yy = [0, 0.25, 1e15];
        double[] zz = [0, 0, 1], exp = [1, 1.00000000000001, 1e100];
        for (int i = 0; i < 3; i++)
        {
            cases.Set($"A{i+1}", xx[i]); cases.Set($"B{i+1}", yy[i]);
            cases.Set($"C{i+1}", zz[i]); cases.Set($"D{i+1}", exp[i]);
        }
        cases.IsError("=INDEX(LINEST(B1:B3,A1:A3,TRUE,TRUE),5,2)", ask);
        cases.IsError("=INDEX(LOGEST(D1:D3,C1:C3,TRUE,TRUE),5,2)", ask);
        cases.IsNear("=INDEX(LINEST(B1:B3,A1:A3),1,2)", 0.125, 1e-14);
        cases.Set("A2", 1); cases.Set("B2", 1); cases.Set("A3", 2); cases.Set("B3", 2.125);
        cases.Set("A4", 1e15); cases.Set("B4", 1e15);
        cases.IsError("=INDEX(LINEST(B1:B4,A1:A4,TRUE,TRUE),5,2)", ask);
        for (int i = 1; i <= 100; i++)
        {
            cases.Set($"G{i}", i); cases.Set($"H{i}", Math.Exp(i / 100.0));
            cases.Set($"I{i}", (double)(32m + i * 1.8m));
        }
        cases.IsNumber("=INDEX(LINEST(I1:I100,G1:G100,TRUE,TRUE),5,2)", 0);
        cases.IsNumber("=INDEX(LOGEST(H1:H100,G1:G100,TRUE,TRUE),5,2)", 0);

    }

    static void FirstDepreciation()
    {
        // Excel for Mac saves zero for the fraction, but Excel for Windows can give other answers.
        T.Covers("AMORDEGRC AMORLINC IFERROR");
        const string formula = "AMORDEGRC(2400,43000,43300,300,A1,0.15,1)";
        var b = new Book();
        b.F("B1", "=" + formula).F("C1", $"=IFERROR({formula},-7)").F("D1", "=IFERROR(B1,-7)");
        foreach (var (period, amount, usable) in new (double, double, bool)[] {
            (0, 740, true), (0.0000001, 0, false), (0.5, 0, false), (0.9999999, 0, false),
            (1, 623, true), (1.5, 623, true), (2, 389, true), (0.5, 0, false) })
        {
            b.Set("A1", period).Calc();
            foreach (string cell in new[] { "B1", "C1", "D1" })
                T.True(b.V(cell).IsNumber && b.V(cell).Number == amount && b.Usable(cell) == usable,
                    $"AMORDEGRC period {period} at {cell}");
        }
        b.F("E1", "=AMORDEGRC(2400,43000,43300,300,{0.25;0.75},0.15)").F("F1", "=IFERROR(E2,-7)").Calc();
        foreach (string cell in new[] { "E1", "E2", "F1" })
            T.True(b.V(cell).IsNumber && b.V(cell).Number == 0 && !b.Usable(cell), "AMORDEGRC spill at " + cell);
        b.F("G1", "=AMORLINC(2400,43000,43300,300,A1,0.15,1)").Calc();
        b.Number("G1", 360);
        T.True(b.Usable("G1"), "AMORLINC still gives a full year");

        foreach (var kind in new[] { FormulaKind.Ordinary, FormulaKind.Dynamic })
        foreach (double saved in new[] { 0d, 99d })
        {
            var w = new Workbook { AgreementCountsAsChecked = true };
            var asset = w.AddSheet("Asset");
            var reader = w.AddSheet("Reader");
            w.BeginLoad();
            asset.SetNumber(0, 0, 0.5);
            asset.LoadFormula(0, 1, formula, Value.Num(saved), true, false, kind);
            reader.LoadFormula(0, 0, "IFERROR(Asset!B1,-7)", Value.Num(saved), true, false, kind);
            w.EndLoad();
            w.Recalculate();
            T.Same(w.VerifySaved().Count == 0, saved == 0, "AMORDEGRC agreement");
            T.True(!asset.IsUsable(0, 1) && !reader.IsUsable(0, 0), "AMORDEGRC after checking saved answers");
            w.ReleaseHolds();
            T.True(asset.GetNumber(0, 1) == 0 && reader.GetNumber(0, 0) == 0 && !asset.IsUsable(0, 1) && !reader.IsUsable(0, 0),
                "taking local answers keeps the fraction for viewing only");
            asset.SetNumber(0, 0, 1);
            w.Recalculate();
            T.True(asset.IsUsable(0, 1) && reader.IsUsable(0, 0) && reader.GetNumber(0, 0) == 623, "a whole period after review");
        }
    }

    /// <summary>
    /// The financial functions. They are compared with Excel's answers formula by formula in EdgeTests. Here each is
    /// held as well to the examples of Excel's documentation, at the digits it shows, and to what must hold between
    /// them: the balance of an annuity, a rate that brings a net present value to nothing, a price and the yield found
    /// from it, a duration and the slope of the price.
    /// </summary>
    static void Financial()
    {
        T.Covers("ACCRINT ACCRINTM AMORDEGRC AMORLINC COUPDAYBS COUPDAYS COUPDAYSNC COUPNCD COUPNUM COUPPCD CUMIPMT CUMPRINC DB DDB DISC DOLLARDE DOLLARFR " +
                 "DURATION EFFECT FV FVSCHEDULE INTRATE IPMT IRR ISPMT MDURATION MIRR NOMINAL NPER NPV ODDFPRICE ODDFYIELD ODDLPRICE ODDLYIELD PDURATION PMT " +
                 "PPMT PRICE PRICEDISC PRICEMAT PV RATE RECEIVED RRI SLN SYD TBILLEQ TBILLPRICE TBILLYIELD VDB XIRR XNPV YIELD YIELDDISC YIELDMAT");
        var b = new Book();
        var inv = CultureInfo.InvariantCulture;
        // What Excel's documentation shows for its own examples: the result must round to the digits shown.
        void Doc(string formula, string shown)
        {
            double expected = double.Parse(shown, inv);
            int point = shown.IndexOf('.');
            double unit = Math.Pow(10, point < 0 ? 0 : -(shown.Length - point - 1));
            Value v = b.Eval("=" + formula);
            T.True(v.IsNumber && Math.Abs(v.Number - expected) <= 0.5000001 * unit, $"{formula}: Excel's documentation shows {shown}, got {Book.Show(v)}");
        }
        double Of(string formula)
        {
            Value v = b.Eval("=" + formula);
            T.True(v.IsNumber, $"{formula}: expected a number, got {Book.Show(v)}");
            return v.Number;
        }

        // ---- annuities ----
        Doc("FV(0.06/12,10,-200,-500,1)", "2581.40"); Doc("FV(0.12/12,12,-1000)", "12682.50"); Doc("FV(0.11/12,35,-2000,,1)", "82846.25"); Doc("FV(0.06/12,12,-100,-1000,1)", "2301.40");
        Doc("PV(0.08/12,12*20,500,,0)", "-59777.15"); Doc("PMT(0.08/12,10,10000)", "-1037.03"); Doc("PMT(0.08/12,10,10000,0,1)", "-1030.16"); Doc("PMT(0.06/12,18*12,0,50000)", "-129.08");
        Doc("NPER(0.12/12,-100,-1000,10000,1)", "59.6738657"); Doc("NPER(0.12/12,-100,-1000,10000)", "60.0821229"); Doc("NPER(0.12/12,-100,-1000)", "-9.57859404");
        Doc("RATE(4*12,-200,8000)", "0.00770147"); Doc("RATE(4*12,-200,8000)*12", "0.09241767");
        Doc("IPMT(0.1/12,1,3*12,8000)", "-66.67"); Doc("IPMT(0.1,3,3,8000)", "-292.45"); Doc("PPMT(0.1/12,1,2*12,2000)", "-75.62"); Doc("PPMT(0.08,10,10,200000)", "-27598.05");
        Doc("ISPMT(0.1/12,1,3*12,8000000)", "-64814.8148"); Doc("CUMIPMT(0.09/12,30*12,125000,13,24,0)", "-11135.23213"); Doc("CUMIPMT(0.09/12,30*12,125000,1,1,0)", "-937.5");
        Doc("CUMPRINC(0.09/12,30*12,125000,13,24,0)", "-934.1071234"); Doc("CUMPRINC(0.09/12,30*12,125000,1,1,0)", "-68.27827118");
        Doc("EFFECT(0.0525,4)", "0.0535427"); Doc("NOMINAL(0.053543,4)", "0.05250032"); Doc("DOLLARDE(1.02,16)", "1.125"); Doc("DOLLARDE(1.1,32)", "1.3125");
        Doc("DOLLARFR(1.125,16)", "1.02"); Doc("DOLLARFR(1.125,32)", "1.04"); Doc("FVSCHEDULE(1,{0.09,0.11,0.1})", "1.33089");
        Doc("PDURATION(0.025,2000,2200)", "3.86"); Doc("PDURATION(0.025/12,1000,1200)", "87.6"); Doc("RRI(96,10000,11000)", "0.0009933");
        Doc("NPV(0.1,-10000,3000,4200,6800)", "1188.44"); Doc("NPV(0.08,8000,9200,10000,12000,14500)-40000", "1922.06"); Doc("NPV(0.08,8000,9200,10000,12000,14500,-9000)-40000", "-3749.47");

        // The balance of an annuity: what is owed, grown, and the payments, grown, come to the future value; and each
        // of the five functions gives back its own argument.
        foreach (var (rate, nper, pmt, pv, type) in new[] { (0.005, 120.0, -450.0, 30000.0, 0.0), (0.07, 12.5, 100.0, -2500.0, 1.0), (-0.02, 8.0, 50.0, 100.0, 1.0), (0.0, 10.0, -5.0, 60.0, 1.0) })
        {
            string r = rate.ToString("R", inv), n = nper.ToString("R", inv), p = pmt.ToString("R", inv), v = pv.ToString("R", inv), t = type.ToString("R", inv);
            double fv = Of($"FV({r},{n},{p},{v},{t})");
            double growth = Math.Pow(1 + rate, nper);
            double balance = rate == 0 ? pv + pmt * nper + fv : pv * growth + pmt * (1 + rate * type) * (growth - 1) / rate + fv;
            T.True(Math.Abs(balance) <= 1e-12 * (Math.Abs(pv * growth) + Math.Abs(fv)), $"FV({r},{n},{p},{v},{t}) leaves a balance of {balance:R}");
            string f = fv.ToString("R", inv);
            b.IsNear($"=PV({r},{n},{p},{f},{t})", pv, 1e-11); b.IsNear($"=PMT({r},{n},{v},{f},{t})", pmt, 1e-11); b.IsNear($"=NPER({r},{p},{v},{f},{t})", nper, 1e-10);
            if (rate > 0) b.IsNear($"=RATE({n},{p},{v},{f},{t})", rate, 1e-7);
        }
        // Interest and principal make the payment; the principal repays the loan; the sums over periods are the cumulative functions.
        b.Set("A1", 0.0075).Set("A2", 36).Set("A3", 12000);
        double payment = Of("PMT(A1,A2,A3)"), interest = 0, principal = 0, interestPart = 0, principalPart = 0;
        for (int per = 1; per <= 36; per++)
        {
            double i = Of($"IPMT(A1,{per},A2,A3)"), q = Of($"PPMT(A1,{per},A2,A3)");
            T.Near(i + q, payment, 1e-12, $"interest and principal of period {per} make the payment");
            interest += i; principal += q;
            if (per is >= 7 and <= 18) { interestPart += i; principalPart += q; }
        }
        T.Near(principal, -12000, 1e-12, "the principal parts repay the loan");
        b.IsNear("=IPMT(A1,1,A2,A3)", -90, 1e-14); b.IsNear("=CUMIPMT(A1,A2,A3,1,36,0)", interest, 1e-12); b.IsNear("=CUMPRINC(A1,A2,A3,1,36,0)", principal, 1e-12);
        b.IsNear("=CUMIPMT(A1,A2,A3,7,18,0)", interestPart, 1e-12); b.IsNear("=CUMPRINC(A1,A2,A3,7,18,0)", principalPart, 1e-12);
        b.IsNear("=ISPMT(0.1,1.5,4,1000)", -62.5, 1e-15); b.IsNear("=NOMINAL(EFFECT(0.0525,4),4)", 0.0525, 1e-13); b.IsNear("=EFFECT(0.0525,4)", Math.Pow(1 + 0.0525 / 4, 4) - 1, 1e-14);
        b.IsNear("=DOLLARFR(DOLLARDE(1.02,16),16)", 1.02, 1e-14); b.IsNear("=DOLLARDE(1.02,16)", 1.125, 1e-14); b.IsNear("=FVSCHEDULE(1,{0.09,0.11,0.1})", 1.09 * 1.11 * 1.1, 1e-15);
        b.IsNear("=RRI(96,10000,11000)", Math.Pow(1.1, 1.0 / 96) - 1, 1e-12); b.IsNear("=PDURATION(0.025,2000,2200)", (Math.Log(2200) - Math.Log(2000)) / Math.Log(1.025), 1e-14);
        b.IsNear("=NPV(0.1,-10000,3000,4200,6800)", -10000 / 1.1 + 3000 / (1.1 * 1.1) + 4200 / (1.1 * 1.1 * 1.1) + 6800 / (1.1 * 1.1 * 1.1 * 1.1), 1e-12);

        // ---- rates of return ----
        double[] flows = [-70000, 12000, 15000, 18000, 21000, 26000];
        for (int i = 0; i < flows.Length; i++) b.Set($"C{i + 1}", flows[i]);
        Doc("IRR(C1:C6)", "0.087"); Doc("IRR(C1:C5)", "-0.021"); Doc("IRR(C1:C3,-0.1)", "-0.444"); b.IsNear("=IRR(C1:C6)", 0.0866309480365315, 1e-9);
        T.True(Math.Abs(Of("NPV(IRR(C1:C6),C1:C6)")) <= 1e-6, "the internal rate of return brings the net present value to nothing");
        T.True(Math.Abs(Of("NPV(IRR(C1:C5),C1:C5)")) <= 1e-6, "and a rate below nothing does too");
        double[] mirr = [-120000, 39000, 30000, 21000, 37000, 46000];
        for (int i = 0; i < mirr.Length; i++) b.Set($"D{i + 1}", mirr[i]);
        Doc("MIRR(D1:D6,0.1,0.12)", "0.1261"); Doc("MIRR(D1:D4,0.1,0.12)", "-0.0480"); Doc("MIRR(D1:D6,0.1,0.14)", "0.1348");
        double paidIn = 0;
        for (int i = 1; i < 6; i++) paidIn += mirr[i] * Math.Pow(1.12, 5 - i);
        b.IsNear("=MIRR(D1:D6,0.1,0.12)", Math.Pow(paidIn / 120000, 1.0 / 5) - 1, 1e-13);
        double[] dated = [-10000, 2750, 4250, 3250, 2750], days = [39448, 39508, 39751, 39859, 39904];
        for (int i = 0; i < dated.Length; i++) b.Set($"E{i + 1}", dated[i]).Set($"F{i + 1}", days[i]);
        // Excel's documentation shows 0.373362535 for this example; the rate that brings the sum to nothing is
        // 0.3733625335. Excel's search stops within 0.000001 percent, by the same documentation.
        Doc("XIRR(E1:E5,F1:F5,0.1)", "0.3733625"); b.IsNear("=XIRR(E1:E5,F1:F5,0.1)", 0.373362535, 1e-8); Doc("XNPV(0.09,E1:E5,F1:F5)", "2086.647602");
        T.True(Math.Abs(Of("XNPV(XIRR(E1:E5,F1:F5),E1:E5,F1:F5)")) <= 1e-6, "the rate of return of dated cash flows brings their net present value to nothing");
        double direct = 0;
        for (int i = 0; i < dated.Length; i++) direct += dated[i] / Math.Pow(1.09, (days[i] - days[0]) / 365);
        b.IsNear("=XNPV(0.09,E1:E5,F1:F5)", direct, 1e-13);

        // Rates close to nothing and close to -1, and very many periods, worked out exactly: the plain formulas lose the figures.
        b.IsNear("=IPMT(-0.9999999,2,3,8000,0,1)", 7999.99919999992017, 1e-14); b.IsNear("=PMT(-0.9999999,3,8000,0,1)", -7.9999991915783078e-11, 1e-14);
        b.IsNear("=CUMIPMT(0.0000001,360,125000,13,24,0)", -0.142708457954182522, 1e-14); b.IsNear("=CUMPRINC(0.0000001,360,125000,13,24,0)", -4166.59916699204223, 1e-14);
        b.IsNear("=EFFECT(0.0525,10000000000)", 0.0539025620783920856, 1e-14); b.IsNear("=NOMINAL(0.053543,10000000000)", 0.052158769755809721, 1e-14);
        b.IsNear("=NPER(0.0000001,-100,-1000,10000,1)", 89.9995005034046045, 1e-14);
        // A year's fraction of a purchase or a first period on 29 February, and an amount of 917.4999999999999 (Excel's own answers).
        b.IsNear("=AMORLINC(2400,33542,33663,300,6,0.15,1)", 181.64383561643831, 1e-14); b.IsNumber("=AMORDEGRC(2400,33542,33663,300,1,0.15,1)", 789);
        b.IsNumber("=AMORDEGRC(2400,45716,46086,300,2,0.15,4)", 347); b.IsNumber("=AMORDEGRC(999.5,44985,44985,99.5,4,0.2,3)", 0);
        // A basis below 0 is refused before its fraction is cut off.
        b.IsError("=YEARFRAC(45000,45366,-0.5)", ErrorCode.Num); b.IsError("=ACCRINTM(39539,39614,0.1,1000,-0.5)", ErrorCode.Num);

        // ---- coupons ----
        const string s11 = "DATE(2011,1,25),DATE(2011,11,15)";
        Doc($"COUPDAYBS({s11},2,1)", "71"); Doc($"COUPDAYS({s11},2,1)", "181"); Doc($"COUPDAYSNC({s11},2,1)", "110"); Doc($"COUPNCD({s11},2,1)", "40678");
        Doc("COUPNUM(DATE(2007,1,25),DATE(2008,11,15),2,1)", "4"); Doc($"COUPPCD({s11},2,1)", "40497");
        // Counted by hand: the coupon before is 15 November 2010, the next 15 May 2011; on a year of 360 days the
        // settlement is 2 months and 10 days on, and half a year has 180 days (182.5 where the year has 365).
        b.IsNumber($"=COUPDAYBS({s11},2,0)", 70); b.IsNumber($"=COUPDAYS({s11},2,0)", 180); b.IsNumber($"=COUPDAYSNC({s11},2,0)", 110);
        // Before a coupon at the end of February where the others are on a 28th or 29th, that one counts as the 30th.
        b.IsNumber("=COUPDAYSNC(DATE(2029,9,18),DATE(2030,8,29),2,0)", 162); b.IsNumber("=COUPDAYSNC(DATE(2005,8,31),DATE(2006,8,29),2,0)", 179);
        b.IsNumber("=COUPDAYSNC(DATE(2000,11,30),DATE(2001,8,28),2,0)", 90); b.IsNumber("=COUPDAYSNC(DATE(2005,11,29),DATE(2006,11,29),4,0)", 91);
        // A long first period to the end of a month, settled before the end of its own; interest on basis 2 to a first coupon at the end of February.
        b.IsNear("=ODDFPRICE(44154,44620,44012,44255,0.0375,0.065,100,4,1)", 96.599802140152875, 1e-13); b.IsNear("=ODDFPRICE(46962,47817,46740,47087,0.0785,0.03,100,2,1)", 109.12318330399624, 1e-13);
        b.IsNear("=ACCRINT(30923,31288,31471,0.0375,1000,2,2)", 56.665521978021978, 1e-13); b.IsError("=ACCRINT(43000,43180,2958465,0.1,1000,2,0,1)", ErrorCode.Num);
        // A first period of just the usual length is not an odd one.
        b.IsError("=ODDFPRICE(46747,47553,46457,46823,0.0785,0.065,100,1,4)", ErrorCode.Num);
        // After a coupon at the end of February, the days to the one on a 28th or 29th itself (Excel's own answers).
        foreach (var (settle, matures, frequency, toNext) in ((string, string, int, double)[])[("2011,3,15", "2015,8,28", 2, 163), ("2011,3,15", "2015,8,29", 2, 164), ("2011,2,28", "2015,8,28", 2, 178), ("2011,3,31", "2015,8,28", 2, 147),
            ("2012,2,29", "2015,8,29", 2, 179), ("2011,3,15", "2015,5,28", 4, 73), ("2011,2,28", "2015,5,28", 4, 88), ("2011,3,15", "2015,8,30", 2, 165), ("2011,3,15", "2015,8,31", 2, 165)])
            b.IsNumber($"=COUPDAYSNC(DATE({settle}),DATE({matures}),{frequency},0)", toNext);
         b.IsNumber($"=COUPDAYS({s11},2,3)", 182.5);
        b.IsNumber($"=COUPDAYBS({s11},2,2)", 71); b.IsNumber($"=COUPDAYSNC({s11},2,2)", 110); b.IsNumber($"=COUPDAYS({s11},2,2)", 180); b.IsNumber($"=COUPDAYS({s11},4,0)", 90);
        b.IsNumber($"=COUPNUM({s11},4,1)", 4); b.IsNumber($"=COUPNCD({s11},4,1)", 40589); b.IsNumber($"=COUPNUM({s11},1,1)", 1); b.IsNumber($"=COUPNCD({s11},1,1)", 40862);
        b.IsNumber($"=COUPNUM({s11},2,1)", 2); b.IsNumber($"=COUPNCD({s11},2,1)-COUPPCD({s11},2,1)-COUPDAYS({s11},2,1)", 0);
        b.IsNumber($"=COUPDAYBS({s11},2,1)+COUPDAYSNC({s11},2,1)-COUPDAYS({s11},2,1)", 0);
        // A bond that pays at the ends of months: the coupon dates are 31 August and the last of February.
        b.IsNumber("=COUPPCD(DATE(2011,10,5),DATE(2030,8,31),2,0)", 40786); b.IsNumber("=COUPNCD(DATE(2011,10,5),DATE(2030,8,31),2,0)", 40968); b.IsNumber("=COUPNCD(DATE(2010,10,5),DATE(2030,8,31),2,0)", 40602);

        // ---- bonds ----
        // Two coupons to go. The first step of Excel's search fails at 35 and succeeds at 36.
        const string terms = "DATE(2011,1,25),DATE(2011,11,15),0.0575";
        foreach (string price in new[] { "75", "95.04287", "112" })
        {
            for (int redemption = 1; redemption <= 35; redemption++)
            {
                Value value = b.Eval($"=YIELD({terms},{price},{redemption},2,0)");
                T.True(value.IsNumber && !b.Usable("Z100"), $"Excel stops at price {price}, redemption {redemption}");
            }
        }
        b.IsNear($"=YIELD({terms},95.04287,36,2,0)", -0.8296504658624347, 1e-10);
        b.IsNear($"=YIELD({terms},75,36,2,0)", -0.6413245835354366, 1e-10);
        b.IsNear($"=YIELD({terms},112,36,2,0)", -0.9445534484244396, 1e-10);
        b.IsNear($"=SUM(IFERROR(YIELD({terms},95.04287,8,2,0),1))", -1.46039429134389, 1e-13);
        T.True(!b.Usable("Z100"), "A yield where Excel takes the fallback must remain for viewing only");
        // With one coupon left the direct expression has no such restriction.
        b.IsNear("=YIELD(DATE(2011,6,25),DATE(2011,11,15),0.0575,95.04287,8,2,0)", -2.2791650716871064, 1e-12);
        Doc("PRICE(DATE(2008,2,15),DATE(2017,11,15),0.0575,0.065,100,2,0)", "94.63436162"); Doc("YIELD(DATE(2008,2,15),DATE(2016,11,15),0.0575,95.04287,100,2,0)", "0.065");
        Doc("DURATION(DATE(2008,1,1),DATE(2016,1,1),0.08,0.09,2,1)", "5.993775"); Doc("MDURATION(DATE(2008,1,1),DATE(2016,1,1),0.08,0.09,2,1)", "5.736");
        Doc("ACCRINT(DATE(2008,3,1),DATE(2008,8,31),DATE(2008,5,1),0.1,1000,2,0)", "16.666667"); Doc("ACCRINT(DATE(2008,3,5),DATE(2008,8,31),DATE(2008,5,1),0.1,1000,2,0,FALSE)", "15.555556");
        Doc("ACCRINT(DATE(2008,4,5),DATE(2008,8,31),DATE(2008,5,1),0.1,1000,2,0,TRUE)", "7.2222222");
        const string s08 = "DATE(2008,2,15),DATE(2017,11,15)";
        foreach (int freq in new[] { 1, 2, 4 })
            for (int basis = 0; basis <= 4; basis++)
            {
                // The yield found from a price gives that price again.
                b.IsNear($"=PRICE({s08},0.0575,YIELD({s08},0.0575,94.6,100,{freq},{basis}),100,{freq},{basis})", 94.6, 1e-11);
                // The modified duration is the slope of the price with accrued interest, as a share of it; Macaulay's is that times 1 + yield / frequency.
                string accrued = basis == 1 ? $"100*0.0575/{freq}*COUPDAYBS({s08},{freq},1)/COUPDAYS({s08},{freq},1)" : $"100*0.0575*YEARFRAC(COUPPCD({s08},{freq},{basis}),DATE(2008,2,15),{basis})";
                double slope = -(Of($"PRICE({s08},0.0575,0.06501,100,{freq},{basis})") - Of($"PRICE({s08},0.0575,0.06499,100,{freq},{basis})")) / 2e-5;
                double dirty = Of($"PRICE({s08},0.0575,0.065,100,{freq},{basis})+{accrued}");
                double modified = Of($"MDURATION({s08},0.0575,0.065,{freq},{basis})");
                T.Near(modified, slope / dirty, 1e-6, $"the modified duration and the slope of the price, {freq} a year, basis {basis}");
                T.Near(Of($"DURATION({s08},0.0575,0.065,{freq},{basis})"), modified * (1 + 0.065 / freq), 1e-14, "Macaulay's duration and the modified one");
            }

        // ---- securities at a discount, interest at maturity, bills ----
        Doc("DISC(DATE(2007,1,25),DATE(2007,6,15),97.975,100,1)", "0.052420213"); Doc("INTRATE(DATE(2008,2,15),DATE(2008,5,15),1000000,1014420,2)", "0.05768");
        Doc("PRICEDISC(DATE(2008,2,16),DATE(2008,3,1),0.0525,100,2)", "99.79583"); Doc("RECEIVED(DATE(2008,2,15),DATE(2008,5,15),1000000,0.0575,2)", "1014584.654");
        Doc("YIELDDISC(DATE(2008,2,16),DATE(2008,3,1),99.795,100,2)", "0.052823"); Doc("ACCRINTM(DATE(2008,4,1),DATE(2008,6,15),0.1,1000,3)", "20.54794521");
        Doc("PRICEMAT(DATE(2008,2,15),DATE(2008,4,13),DATE(2007,11,11),0.061,0.061,0)", "99.98449888"); Doc("YIELDMAT(DATE(2008,3,15),DATE(2008,11,3),DATE(2007,11,8),0.0625,100.0123,0)", "0.060954");
        Doc("TBILLEQ(DATE(2008,3,31),DATE(2008,6,1),0.0914)", "0.09415149"); Doc("TBILLPRICE(DATE(2008,3,31),DATE(2008,6,1),0.09)", "98.45"); Doc("TBILLYIELD(DATE(2008,3,31),DATE(2008,6,1),98.45)", "0.091416963");
        const string s07 = "DATE(2007,1,25),DATE(2007,6,15)";
        for (int basis = 0; basis <= 4; basis++)
        {
            // Each is its textbook formula on the part of a year between the dates, which YEARFRAC counts.
            double years = Of($"YEARFRAC({s07},{basis})");
            b.IsNear($"=DISC({s07},97.975,100,{basis})", (100 - 97.975) / 100 / years, 1e-14); b.IsNear($"=INTRATE({s07},1000000,1014420,{basis})", (1014420.0 - 1000000) / 1000000 / years, 1e-14);
            b.IsNear($"=PRICEDISC({s07},0.0525,100,{basis})", 100 - 0.0525 * 100 * years, 1e-14); b.IsNear($"=RECEIVED({s07},1000000,0.0575,{basis})", 1000000 / (1 - 0.0575 * years), 1e-14);
            b.IsNear($"=YIELDDISC({s07},99.795,100,{basis})", (100 - 99.795) / 99.795 / years, 1e-14); b.IsNear($"=ACCRINTM({s07},0.1,1000,{basis})", 1000 * 0.1 * years, 1e-14);
            b.IsNear($"=YIELDMAT(DATE(2008,3,15),DATE(2008,11,3),DATE(2007,11,8),0.0625,PRICEMAT(DATE(2008,3,15),DATE(2008,11,3),DATE(2007,11,8),0.0625,0.0725,{basis}),{basis})", 0.0725, 1e-12);
            b.IsNear($"=ODDFYIELD(DATE(2008,11,11),DATE(2021,3,1),DATE(2008,10,15),DATE(2009,3,1),0.0785,ODDFPRICE(DATE(2008,11,11),DATE(2021,3,1),DATE(2008,10,15),DATE(2009,3,1),0.0785,0.0625,100,2,{basis}),100,2,{basis})", 0.0625, 1e-10);
            b.IsNear($"=ODDLYIELD(DATE(2008,2,7),DATE(2008,6,15),DATE(2007,10,15),0.0375,ODDLPRICE(DATE(2008,2,7),DATE(2008,6,15),DATE(2007,10,15),0.0375,0.0405,100,2,{basis}),100,2,{basis})", 0.0405, 1e-12);
        }
        // A bill of 62 days.
        b.IsNear("=TBILLPRICE(DATE(2008,3,31),DATE(2008,6,1),0.09)", 100 * (1 - 0.09 * 62 / 360), 1e-15); b.IsNear("=TBILLYIELD(DATE(2008,3,31),DATE(2008,6,1),98.45)", (100 - 98.45) / 98.45 * 360 / 62, 1e-14);
        b.IsNear("=TBILLEQ(DATE(2008,3,31),DATE(2008,6,1),0.0914)", 365 * 0.0914 / (360 - 0.0914 * 62), 1e-14);
        Doc("ODDFPRICE(DATE(2008,11,11),DATE(2021,3,1),DATE(2008,10,15),DATE(2009,3,1),0.0785,0.0625,100,2,1)", "113.597717");
        Doc("ODDFYIELD(DATE(2008,11,11),DATE(2021,3,1),DATE(2008,10,15),DATE(2009,3,1),0.0575,84.5,100,2,0)", "0.0772455");
        Doc("ODDLPRICE(DATE(2008,2,7),DATE(2008,6,15),DATE(2007,10,15),0.0375,0.0405,100,2,0)", "99.87828601");
        // By the formula of Excel's documentation, the days counted by hand on a year of 360: 171 from the last coupon
        // to maturity, 116 of them before settlement and 55 after, in a half year of 180; the coupon is 1.875.
        Doc("ODDLYIELD(DATE(2008,4,20),DATE(2008,6,15),DATE(2007,12,24),0.0375,99.875,100,2,0)", "0.0451922");
        double paid = 99.875 + 116.0 / 180 * 1.875;
        b.IsNear("=ODDLYIELD(DATE(2008,4,20),DATE(2008,6,15),DATE(2007,12,24),0.0375,99.875,100,2,0)", (100 + 171.0 / 180 * 1.875 - paid) / paid * (2 / (55.0 / 180)), 1e-14);
        // The same for the price: 240 days from the last coupon to maturity, 112 before settlement and 128 after.
        b.IsNear("=ODDLPRICE(DATE(2008,2,7),DATE(2008,6,15),DATE(2007,10,15),0.0375,0.0405,100,2,0)", (100 + 240.0 / 180 * 1.875) / (1 + 128.0 / 180 * 0.0405 / 2) - 112.0 / 180 * 1.875, 1e-14);

        // ---- depreciation ----
        Doc("DB(1000000,100000,6,1,7)", "186083.33"); Doc("DB(1000000,100000,6,2,7)", "259639.42"); Doc("DB(1000000,100000,6,3,7)", "176814.44"); Doc("DB(1000000,100000,6,4,7)", "120410.64");
        Doc("DB(1000000,100000,6,5,7)", "81999.64"); Doc("DB(1000000,100000,6,6,7)", "55841.76"); Doc("DB(1000000,100000,6,7,7)", "15845.10");
        Doc("DDB(2400,300,10*365,1)", "1.31506849"); Doc("DDB(2400,300,10*12,1,2)", "40.00"); Doc("DDB(2400,300,10,1,2)", "480.00"); Doc("DDB(2400,300,10,2,1.5)", "306.00"); Doc("DDB(2400,300,10,10)", "22.1225472");
        Doc("VDB(2400,300,10*365,0,1)", "1.32"); Doc("VDB(2400,300,10*12,0,1)", "40.00"); Doc("VDB(2400,300,10,0,1)", "480.00"); Doc("VDB(2400,300,10*12,6,18)", "396.31");
        Doc("VDB(2400,300,10*12,6,18,1.5)", "311.81"); Doc("VDB(2400,300,10,0,0.875,1.5)", "315.00");
        Doc("SLN(30000,7500,10)", "2250"); Doc("SYD(30000,7500,10,1)", "4090.91"); Doc("SYD(30000,7500,10,10)", "409.09");
        Doc("AMORDEGRC(2400,DATE(2008,8,19),DATE(2008,12,31),300,1,0.15,1)", "776"); Doc("AMORLINC(2400,DATE(2008,8,19),DATE(2008,12,31),300,1,0.15,1)", "360");
        // What is written off in all comes to the cost less the salvage.
        double syd = 0, ddb = 0, linear = 0, firstThree = 0;
        for (int per = 1; per <= 10; per++)
        {
            syd += Of($"SYD(30000,7500,10,{per})"); double d = Of($"DDB(2400,300,10,{per})"); ddb += d;
            if (per <= 3) firstThree += d;
        }
        for (int per = 0; per <= 7; per++) linear += Of($"AMORLINC(2400,DATE(2008,8,19),DATE(2008,12,31),300,{per},0.15,1)");
        T.Near(syd, 22500, 1e-14, "the sum of the years' digits"); T.Near(ddb, 2100, 1e-13, "the double-declining balance stops at the salvage"); T.Near(linear, 2100, 1e-13, "the French straight line");
        b.IsNear("=VDB(2400,300,10,0,10)", 2100, 1e-13); b.IsNear("=VDB(2400,300,10,2,5)", Of("VDB(2400,300,10,0,5)") - Of("VDB(2400,300,10,0,2)"), 1e-13); b.IsNear("=VDB(2400,300,10,0,3,2,TRUE)", firstThree, 1e-14);
        // The first period of the declining French method: 134 of the 366 days of 2008 at 15% times 2.5, rounded.
        b.IsNumber("=AMORDEGRC(2400,DATE(2008,8,19),DATE(2008,12,31),300,0,0.15,1)", 330); b.IsNumber("=SLN(30000,7500,10)", 2250);

        // ---- a rate found by stepping, saved by another program ----
        double irr = Of("IRR(C1:C6)");
        var near = new Book();
        for (int i = 0; i < flows.Length; i++) near.Set($"C{i + 1}", flows[i]);
        near.Saved("D1", "IRR(C1:C6)", Value.Num(irr + 5e-9)).Saved("D2", "IRR(C1:C6)*12", Value.Num((irr - 3e-8) * 12)).Saved("D3", "PMT(0.01,12,1000)", Value.Num(Of("PMT(0.01,12,1000)")));
        T.Same(near.W.VerifySaved().Count, 0, "a rate that another program stopped a hair away from is the same rate");
        T.True(near.Usable("D1") && near.Usable("D2"), "and its result may be used");
        var far = new Book();
        for (int i = 0; i < flows.Length; i++) far.Set($"C{i + 1}", flows[i]);
        far.Saved("D1", "IRR(C1:C6)", Value.Num(irr + 1e-5)).Saved("D2", "PMT(0.01,12,1000)", Value.Num(Of("PMT(0.01,12,1000)") * (1 + 1e-9)));
        T.Same(far.W.VerifySaved().Count, 2, "a rate a thousandth of a percent away is another rate, and a payment that differs in the ninth digit another payment");
        T.True(!far.Usable("D1") && far.State("D1").Held && far.State("D2").Held, "both are on hold");
    }

    static void Engineering()
    {
        T.Covers("BIN2DEC BIN2HEX BIN2OCT DEC2BIN DEC2HEX DEC2OCT HEX2BIN HEX2DEC HEX2OCT OCT2BIN OCT2DEC OCT2HEX " +
                 "COMPLEX IMABS IMAGINARY IMARGUMENT IMCONJUGATE IMCOS IMCOSH IMCOT IMCSC IMCSCH IMDIV IMEXP IMLN IMLOG10 IMLOG2 IMPOWER IMPRODUCT IMREAL IMSEC " +
                 "IMSECH IMSIN IMSINH IMSQRT IMSUB IMSUM IMTAN CONVERT");
        var b = new Book();
        var inv = CultureInfo.InvariantCulture;

        // ---- numbers in bases 2, 8 and 16: the examples of Excel's documentation ----
        b.IsNumber("=BIN2DEC(1100100)", 100); b.IsNumber("=BIN2DEC(1111111111)", -1);
        b.IsText("=BIN2HEX(11111011,4)", "00FB"); b.IsText("=BIN2HEX(1110)", "E"); b.IsText("=BIN2HEX(1111111111)", "FFFFFFFFFF");
        b.IsText("=BIN2OCT(1001,3)", "011"); b.IsText("=BIN2OCT(1100100)", "144"); b.IsText("=BIN2OCT(1111111111)", "7777777777");
        b.IsText("=DEC2BIN(9,4)", "1001"); b.IsText("=DEC2BIN(-100)", "1110011100");
        b.IsText("=DEC2HEX(100,4)", "0064"); b.IsText("=DEC2HEX(-54)", "FFFFFFFFCA"); b.IsText("=DEC2HEX(28)", "1C"); b.IsError("=DEC2HEX(64,1)", ErrorCode.Num);
        b.IsText("=DEC2OCT(58,3)", "072"); b.IsText("=DEC2OCT(-100)", "7777777634");
        b.IsText("=HEX2BIN(\"F\",8)", "00001111"); b.IsText("=HEX2BIN(\"B7\")", "10110111"); b.IsText("=HEX2BIN(\"FFFFFFFFFF\")", "1111111111");
        b.IsNumber("=HEX2DEC(\"A5\")", 165); b.IsNumber("=HEX2DEC(\"FFFFFFFF5B\")", -165); b.IsNumber("=HEX2DEC(\"3DA408B9\")", 1034160313);
        b.IsText("=HEX2OCT(\"F\",3)", "017"); b.IsText("=HEX2OCT(\"3B4E\")", "35516"); b.IsText("=HEX2OCT(\"FFFFFFFF00\")", "7777777400");
        b.IsText("=OCT2BIN(3,3)", "011"); b.IsText("=OCT2BIN(7777777000)", "1000000000");
        b.IsNumber("=OCT2DEC(54)", 44); b.IsNumber("=OCT2DEC(7777777533)", -165);
        b.IsText("=OCT2HEX(100,4)", "0040"); b.IsText("=OCT2HEX(7777777533)", "FFFFFFFF5B");

        // Every conversion beside whole-number arithmetic: a negative number is written as its distance above the tenth power of the base.
        static string Digits(long value, int radix)
        {
            string s = "";
            do { s = "0123456789ABCDEF"[(int)(value % radix)] + s; value /= radix; } while (value > 0);
            return s;
        }
        (string Name, int Radix, long Half)[] bases = [("BIN", 2, 512), ("OCT", 8, 536870912), ("HEX", 16, 549755813888)];
        long[] wholes = [0, 1, 2, 7, 8, 9, 15, 16, 100, 255, 256, 511, 512, -1, -2, -100, -511, -512, -513, 4095, 65535, 1048576, 536870911, 536870912, -536870912, -536870913,
                         123456789, -123456789, 549755813887, 549755813888, -549755813888, -549755813889, 68719476735, -68719476736];
        foreach (long n in wholes)
            foreach (var (name, radix, half) in bases)
            {
                string number = n.ToString(inv);
                if (n < -half || n >= half) { b.IsError($"=DEC2{name}({number})", ErrorCode.Num); continue; }
                string digits = Digits(n < 0 ? n + 2 * half : n, radix);
                b.IsText($"=DEC2{name}({number})", digits);
                b.IsNumber($"={name}2DEC(\"{digits}\")", n);
                b.IsNumber($"={name}2DEC(\"{digits.ToLowerInvariant()}\")", n);
                foreach (var (other, otherRadix, otherHalf) in bases)
                {
                    if (other == name) continue;
                    if (n < -otherHalf || n >= otherHalf) b.IsError($"={name}2{other}(\"{digits}\")", ErrorCode.Num);
                    else b.IsText($"={name}2{other}(\"{digits}\")", Digits(n < 0 ? n + 2 * otherHalf : n, otherRadix));
                }
            }
        // A fraction is cut off; a negative number takes all ten digits; the places run from 1 to 10 and must be enough.
        b.IsText("=DEC2BIN(9.9)", "1001"); b.IsText("=DEC2BIN(-9.9)", "1111110111"); b.IsText("=DEC2BIN(-9,4)", "1111110111"); b.IsText("=DEC2BIN(9,10)", "0000001001"); b.IsText("=DEC2BIN(9,4.9)", "1001");
        b.IsError("=DEC2BIN(9,3)", ErrorCode.Num); b.IsError("=DEC2BIN(9,0)", ErrorCode.Num); b.IsError("=DEC2BIN(9,11)", ErrorCode.Num); b.IsError("=DEC2BIN(\"x\")", ErrorCode.Value);
        b.IsError("=BIN2DEC(\"12\")", ErrorCode.Num); b.IsError("=BIN2DEC(\"11111111111\")", ErrorCode.Num); b.IsError("=BIN2DEC(TRUE)", ErrorCode.Value); b.IsError("=HEX2DEC(\"G\")", ErrorCode.Num);
        b.IsError("=OCT2DEC(\"8\")", ErrorCode.Num); b.IsError("=HEX2BIN(\"200\")", ErrorCode.Num); b.IsText("=HEX2BIN(\"1FF\")", "111111111");

        // ---- complex numbers: the examples of Excel's documentation, to the last digit it shows ----
        // (The texts of IMSEC and IMTAN were not to hand: theirs are the engine's own, which stand beside .NET's arithmetic below like all the rest.)
        b.IsText("=COMPLEX(3,4)", "3+4i"); b.IsText("=COMPLEX(3,4,\"j\")", "3+4j"); b.IsText("=COMPLEX(0,1)", "i"); b.IsText("=COMPLEX(1,0)", "1");
        b.IsNumber("=IMABS(\"5+12i\")", 13); b.IsNumber("=IMAGINARY(\"3+4i\")", 4); b.IsNumber("=IMAGINARY(\"0-j\")", -1); b.IsNumber("=IMAGINARY(4)", 0); b.IsNumber("=IMREAL(\"6-9i\")", 6);
        b.IsNear("=IMARGUMENT(\"3+4i\")", Math.Atan2(4, 3), 1e-15);
        b.IsText("=IMCONJUGATE(\"3+4i\")", "3-4i");
        b.IsText("=IMCOS(\"1+i\")", "0.833730025131149-0.988897705762865i");
        b.IsText("=IMCOSH(\"4+3i\")", "-27.0349456030742+3.85115333481178i");
        b.IsText("=IMCOT(\"4+3i\")", "0.00490118239430447-0.999266927805902i");
        b.IsText("=IMCSC(\"4+3i\")", "-0.0754898329158637+0.0648774713706355i");
        b.IsText("=IMCSCH(\"4+3i\")", "-0.036275889628626-0.0051744731840194i");
        b.IsText("=IMDIV(\"-238+240i\",\"10+24i\")", "5+12i");
        b.IsText("=IMEXP(\"1+i\")", "1.46869393991589+2.28735528717884i");
        b.IsText("=IMLN(\"3+4i\")", "1.6094379124341+0.927295218001612i");
        b.IsText("=IMLOG10(\"3+4i\")", "0.698970004336019+0.402719196273373i");
        b.IsText("=IMLOG2(\"3+4i\")", "2.32192809488736+1.33780421245098i");
        b.IsText("=IMPOWER(\"2+3i\",3)", "-46+9i");
        b.IsText("=IMPRODUCT(\"3+4i\",\"5-3i\")", "27+11i"); b.IsText("=IMPRODUCT(\"1+2i\",30)", "30+60i");
        b.IsText("=IMSEC(\"4+3i\")", "-0.065294027857947-0.0752249603027732i");
        b.IsText("=IMSECH(\"4+3i\")", "-0.0362534969158689-0.00516434460775318i");
        b.IsText("=IMSIN(\"4+3i\")", "-7.61923172032141-6.548120040911i");
        b.IsText("=IMSINH(\"4+3i\")", "-27.0168132580039+3.85373803791938i");
        b.IsText("=IMSQRT(\"1+i\")", "1.09868411346781+0.455089860562227i");
        b.IsText("=IMSUB(\"13+4i\",\"5+3i\")", "8+i"); b.IsText("=IMSUM(\"3+4i\",\"5-3i\")", "8+i");
        b.IsText("=IMTAN(\"4+3i\")", "0.00490825806749606+1.00070953606723i");

        // Beside .NET's own complex numbers (System.Numerics.Complex): each part within 1E-12 of the size of the answer.
        void Beside(string formula, Cplx want)
        {
            Value re = b.Eval($"=IMREAL({formula})", "Z100"), im = b.Eval($"=IMAGINARY({formula})", "Z101");
            double size = Cplx.Abs(want);
            T.True(re.IsNumber && im.IsNumber && Math.Abs(re.Number - want.Real) <= 1e-12 * size && Math.Abs(im.Number - want.Imaginary) <= 1e-12 * size,
                   $"{formula}: .NET gives {want.Real.ToString("R", inv)} and {want.Imaginary.ToString("R", inv)}i, got {Book.Show(re)} and {Book.Show(im)}");
        }
        static string Text(Cplx z) => z.Real.ToString("R", CultureInfo.InvariantCulture) + (z.Imaginary < 0 ? "" : "+") + z.Imaginary.ToString("R", CultureInfo.InvariantCulture) + "i";
        Cplx[] points = [new(3, 4), new(3, -4), new(-3, 4), new(-3, -4), new(1, 1), new(0, 1), new(0, -1), new(2.5, 0), new(-2, 0), new(0.5, 0.25), new(0.01, -0.02), new(1.25, -7.5),
                         new(-6.5, 0.125), new(10, 3), new(0.1, 0.2), new(12, -5)];
        (string Name, Func<Cplx, Cplx> F)[] ofOne =
        [
            ("IMCONJUGATE", Cplx.Conjugate), ("IMCOS", Cplx.Cos), ("IMCOSH", Cplx.Cosh), ("IMCOT", z => Cplx.Cos(z) / Cplx.Sin(z)), ("IMCSC", z => 1 / Cplx.Sin(z)),
            ("IMCSCH", z => 1 / Cplx.Sinh(z)), ("IMEXP", Cplx.Exp), ("IMLN", z => Cplx.Log(z)), ("IMLOG10", Cplx.Log10), ("IMLOG2", z => Cplx.Log(z) / Math.Log(2)),
            ("IMSEC", z => 1 / Cplx.Cos(z)), ("IMSECH", z => 1 / Cplx.Cosh(z)), ("IMSIN", Cplx.Sin), ("IMSINH", Cplx.Sinh), ("IMSQRT", Cplx.Sqrt), ("IMTAN", Cplx.Tan),
        ];
        foreach (var z in points)
        {
            string text = Text(z);
            foreach (var (name, f) in ofOne) Beside($"{name}(\"{text}\")", f(z));
            b.IsNear($"=IMABS(\"{text}\")", Cplx.Abs(z), 1e-15); b.IsNear($"=IMARGUMENT(\"{text}\")", z.Phase, 1e-15);
            b.IsNumber($"=IMREAL(\"{text}\")", z.Real); b.IsNumber($"=IMAGINARY(\"{text}\")", z.Imaginary);
            Beside($"COMPLEX({z.Real.ToString("R", inv)},{z.Imaginary.ToString("R", inv)})", z);
            foreach (double n in (double[])[0, 1, 2, 3, -1, -2, 0.5, 2.5, 10, -0.75]) Beside($"IMPOWER(\"{text}\",{n.ToString("R", inv)})", Cplx.Pow(z, n));
            foreach (var w in points)
            {
                string other = Text(w);
                Beside($"IMDIV(\"{text}\",\"{other}\")", z / w); Beside($"IMSUB(\"{text}\",\"{other}\")", z - w);
                Beside($"IMSUM(\"{text}\",\"{other}\",\"1-2i\")", z + w + new Cplx(1, -2)); Beside($"IMPRODUCT(\"{text}\",\"{other}\",\"1-2i\")", z * w * new Cplx(1, -2));
            }
        }
        // The rules: i or j, never both; what has no value is #NUM!, text that is no complex number too, a logical value #VALUE!.
        b.IsText("=IMSUM(\"1+j\",\"2+3j\")", "3+4j"); b.IsError("=IMSUM(\"1+i\",\"1+j\")", ErrorCode.Value); b.IsError("=IMSUB(\"1+i\",\"1+j\")", ErrorCode.Num);
        b.IsError("=IMLN(0)", ErrorCode.Num); b.IsError("=IMDIV(\"1+i\",0)", ErrorCode.Num); b.IsError("=IMARGUMENT(0)", ErrorCode.Div0); b.IsError("=IMABS(\"abc\")", ErrorCode.Num);
        b.IsError("=IMABS(TRUE)", ErrorCode.Value); b.IsError("=COMPLEX(3,4,\"k\")", ErrorCode.Value); b.IsText("=IMPOWER(0,2)", "0"); b.IsError("=IMPOWER(0,0)", ErrorCode.Num);
        b.IsText("=IMPOWER(\"3+4i\",2)", "-7+24i"); b.IsText("=IMSQRT(\"3+4i\")", "2+i"); b.IsText("=IMSUM(\"0.5-i\",\"-0.5+i\")", "0"); b.IsText("=COMPLEX(1.5,-1)", "1.5-i");
        // Each part of a product, a quotient or a whole power is exact and rounded once: also where two products cancel out, wholly or but for
        // their last figures, and where a step on the way is beyond the numbers there are.
        foreach (var (formula, text) in (ReadOnlySpan<(string, string)>)
        [
            ("IMPRODUCT(\"1.1+1.21i\",\"1.1+i\")", "2.431i"), ("IMPRODUCT(\"1.1+1.2100000000001i\",\"1.1+i\")", "-0.0000000000001+2.43100000000011i"), ("IMDIV(\"1.1+1.21i\",\"1.1-i\")", "1.1i"),
            ("IMPRODUCT(\"1E200\",\"1E200\",\"1E-300\")", "1E+100"), ("IMPRODUCT(\"1E-200\",\"1E-200\",\"1E300\")", "1E-100"),
            ("IMDIV(\"1E-200+2E-200i\",\"3E-200+4E-200i\")", "0.44+0.08i"), ("IMDIV(\"3E200+4E200i\",\"1E200i\")", "4-3i"),
            ("IMPOWER(\"1+1.73205080756888i\",3)", "-8.00000000000003-1.6238835321951E-14i"), ("IMPOWER(\"1.1+1.1i\",4)", "-5.8564"), ("IMPOWER(\"1E-30+i\",1024)", "1-1.024E-27i"),
            ("IMPOWER(\"1+i\",2000)", "1.07150860718627E+301"), ("IMPOWER(\"-1\",0.5)", "i"), ("IMLN(\"0.6+0.8i\")", "0.927295218001612i"), ("IMLOG10(\"0.28+0.96i\")", "0.558937961295095i"),
            ("IMLN(\"0.600000000001+0.8i\")", "6.0000000000014E-13+0.927295218000812i"),
        ])
        {
            Value shown = b.Eval("=" + formula, "Z102");
            T.True(shown.IsText && shown.Text == text && b.Usable("Z102"), $"={formula} is {text}, got {Book.Show(shown)}");
        }
        // The error of a power that is no whole one, or too long to be multiplied out, grows with it; a part may be all error.
        foreach (string formula in (string[])["IMPOWER(\"1.0000001+0.0000001i\",134217728)", "IMPOWER(\"1+1.73205080756888i\",1.5)", "IMPOWER(\"2+3i\",70.5)"])
        {
            Value shown = b.Eval("=" + formula, "Z102");
            T.True(shown.IsText && !b.Usable("Z102"), $"={formula} is for viewing only, got {Book.Show(shown)}");
        }
        b.Set("D1", "1+2i").Set("D2", 3).Set("D3", "-i");
        b.IsText("=IMSUM(D1:D4)", "4+i"); b.IsText("=IMPRODUCT(D1:D3)", "6-3i"); b.IsText("=IMPRODUCT(D1:D4)", "0");

        // A complex number another program saved with other last digits is the same answer; another number, another letter or other text is not.
        var same = new Book();
        same.Saved("A1", "IMSIN(\"4+3i\")", Value.Str("-7.61923172032142-6.54812004091099i")).Saved("A2", "IMEXP(\"1+i\")&\"\"", Value.Str("1.4686939399159+2.28735528717883i"))
            .Saved("A3", "IMPOWER(\"i\",2)", Value.Str("-1+1.22514845490862E-16i")).Saved("A4", "IMSQRT(\"-4\")", Value.Str("1.22514845490862E-16+2i"));
        T.Same(same.W.VerifySaved().Count, 0, "complex numbers that differ in their last digits are the same numbers");
        T.True(same.Usable("A1") && !same.State("A1").Held && same.Usable("A3"), "and the formulas' own results are in use");
        var apart = new Book();
        apart.Saved("A1", "IMSIN(\"4+3i\")", Value.Str("-7.61923172032141-6.548120050911i")).Saved("A2", "IMSIN(\"4+3i\")", Value.Str("-7.61923172032141-6.548120040911j"))
             .Saved("A3", "DEC2BIN(9)", Value.Str("1000")).Saved("A4", "IMSIN(\"4+3i\")", Value.Str("about -7.6-6.5i"));
        T.Same(apart.W.VerifySaved().Count, 4, "another complex number, another letter, a number in base 2 that differs by one, and text that is no number are all differences");
        T.True(apart.State("A1").Held && !apart.Usable("A1") && apart.State("A3").Held, "and the formulas are on hold");

        // ---- CONVERT: Excel's documented examples, then the units' own definitions ----
        b.IsNear("=CONVERT(1,\"lbm\",\"kg\")", 0.45359237, 1e-15); b.IsNear("=CONVERT(68,\"F\",\"C\")", 20, 1e-14); b.IsError("=CONVERT(2.5,\"ft\",\"sec\")", ErrorCode.NA);
        b.IsNear("=CONVERT(CONVERT(100,\"ft\",\"m\"),\"ft\",\"m\")", 9.290304, 1e-14);
        (string From, string To, double Factor)[] exact =
        [
            ("in", "m", 0.0254), ("ft", "m", 0.3048), ("yd", "m", 0.9144), ("mi", "m", 1609.344), ("Nmi", "m", 1852), ("ang", "m", 1e-10), ("ly", "m", 9460730472580800), ("ell", "in", 45),
            ("in", "Pica", 72), ("in", "pica", 6), ("lbm", "g", 453.59237), ("ozm", "g", 28.349523125), ("grain", "g", 0.06479891), ("stone", "lbm", 14), ("ton", "lbm", 2000), ("uk_ton", "lbm", 2240),
            ("cwt", "lbm", 100), ("uk_cwt", "lbm", 112), ("yr", "day", 365.25), ("day", "hr", 24), ("hr", "mn", 60), ("mn", "sec", 60), ("atm", "Pa", 101325), ("atm", "Torr", 760),
            ("N", "dyn", 100000), ("lbf", "N", 4.4482216152605), ("pond", "N", 0.00980665), ("J", "e", 10000000), ("c", "J", 4.184), ("cal", "J", 4.1868), ("Wh", "J", 3600), ("BTU", "J", 1055.05585262),
            ("PS", "W", 735.49875), ("HP", "W", 745.69987158227022), ("T", "ga", 10000), ("gal", "l", 3.785411784), ("uk_gal", "l", 4.54609), ("uk_pt", "l", 0.56826125), ("gal", "qt", 4), ("qt", "pt", 2),
            ("pt", "cup", 2), ("cup", "oz", 8), ("oz", "tbs", 2), ("tbs", "tsp", 3), ("tspm", "ml", 5), ("barrel", "gal", 42), ("bushel", "in3", 2150.42), ("GRT", "ft3", 100), ("MTON", "ft3", 40),
            ("m3", "l", 1000), ("uk_acre", "m2", 4046.8564224), ("ha", "ar", 100), ("Morgen", "m2", 2500), ("byte", "bit", 8), ("kn", "m/h", 1852), ("admkn", "m/h", 1853.184), ("mph", "m/s", 0.44704),
            ("mi", "ft", 5280), ("ft", "in", 12), ("yd", "ft", 3), ("mi2", "uk_acre", 640), ("uk_acre", "yd2", 4840), ("ft3", "in3", 1728), ("flb", "J", 1.3558179483314004),
        ];
        foreach (var (from, to, factor) in exact)
        {
            b.IsNear($"=CONVERT(1,\"{from}\",\"{to}\")", factor, 1e-14);
            b.IsNear($"=CONVERT({factor.ToString("R", inv)},\"{to}\",\"{from}\")", 1, 1e-14);
        }
        // Temperatures, by their definitions; multiples by their prefixes, to the power of the unit and in twos for bits and bytes.
        b.IsNear("=CONVERT(100,\"C\",\"F\")", 212, 1e-14); b.IsNear("=CONVERT(-40,\"F\",\"C\")", -40, 1e-14); b.IsNear("=CONVERT(0,\"C\",\"K\")", 273.15, 1e-15); b.IsNear("=CONVERT(80,\"Reau\",\"C\")", 100, 1e-14);
        b.IsNear("=CONVERT(671.67,\"Rank\",\"F\")", 212, 1e-13); b.IsNear("=CONVERT(300,\"K\",\"cel\")", 26.85, 1e-13); b.IsNear("=CONVERT(1,\"kK\",\"C\")", 726.85, 1e-13);
        b.IsNear("=CONVERT(1,\"km\",\"m\")", 1000, 1e-15); b.IsNear("=CONVERT(1,\"kibyte\",\"byte\")", 1024, 1e-15); b.IsNear("=CONVERT(1,\"Mibit\",\"kbit\")", 1048.576, 1e-14);
        b.IsNear("=CONVERT(1,\"km2\",\"m2\")", 1e6, 1e-15); b.IsNear("=CONVERT(1,\"cm3\",\"ml\")", 1, 1e-14); b.IsNear("=CONVERT(3,\"dam\",\"dm\")", 300, 1e-14); b.IsNear("=CONVERT(1,\"mg\",\"ug\")", 1000, 1e-14);
        // A unit of another kind, an unknown one, a prefix on a unit that takes none, a binary prefix on what is not information: #N/A. Capitals matter.
        b.IsError("=CONVERT(1,\"m\",\"g\")", ErrorCode.NA); b.IsError("=CONVERT(1,\"KG\",\"g\")", ErrorCode.NA); b.IsError("=CONVERT(1,\"kft\",\"m\")", ErrorCode.NA); b.IsError("=CONVERT(1,\"kim\",\"m\")", ErrorCode.NA);
        b.IsError("=CONVERT(1,TRUE,\"m\")", ErrorCode.Value); b.IsError("=CONVERT(\"x\",\"m\",\"cm\")", ErrorCode.Value);
    }

    static void Database()
    {
        T.Covers("DAVERAGE DCOUNT DCOUNTA DGET DMAX DMIN DPRODUCT DSTDEV DSTDEVP DSUM DVAR DVARP");
        // Writes the array that a formula ends with into spare cells (text, TRUE or FALSE, or a number each) and gives the formula with the cells' address there.
        static string Block(Book b, string formula, ref int spare)
        {
            int open = formula.LastIndexOf('{'), close = formula.LastIndexOf('}');
            string[] rows = formula[(open + 1)..close].Split(';');
            int width = 1;
            for (int r = 0; r < rows.Length; r++)
            {
                string[] items = rows[r].Split(',');
                width = Math.Max(width, items.Length);
                for (int c = 0; c < items.Length; c++)
                {
                    string at = $"{(char)('S' + c)}{spare + r}", item = items[c];
                    if (item.StartsWith('"')) b.Set(at, item[1..^1]);
                    else if (item is "TRUE" or "FALSE") b.Set(at, item == "TRUE");
                    else b.Set(at, double.Parse(item, CultureInfo.InvariantCulture));
                }
            }
            string block = $"S{spare}:{(char)('S' + width - 1)}{spare + rows.Length - 1}";
            spare += rows.Length + 1;
            return formula[..open] + block + formula[(close + 1)..];
        }
        static Book Orchard()
        {
            // The orchard of Excel's documentation: the criteria in A1:F3, the trees in A5:E11.
            var b = new Book();
            string[] headers = ["Tree", "Height", "Age", "Yield", "Profit", "Height"];
            for (int c = 0; c < 6; c++) b.Set($"{(char)('A' + c)}1", headers[c]);
            b.Set("A2", "=Apple").Set("B2", ">10").Set("F2", "<16").Set("A3", "=Pear");
            for (int c = 0; c < 5; c++) b.Set($"{(char)('A' + c)}5", headers[c]);
            (string Tree, double Height, double Age, double Yield, double Profit)[] trees =
                [("Apple", 18, 20, 14, 105), ("Pear", 12, 12, 10, 96), ("Cherry", 13, 14, 9, 105), ("Apple", 14, 15, 10, 75), ("Pear", 9, 8, 8, 76.8), ("Apple", 8, 9, 6, 45)];
            for (int i = 0; i < trees.Length; i++)
                b.Set($"A{6 + i}", trees[i].Tree).Set($"B{6 + i}", trees[i].Height).Set($"C{6 + i}", trees[i].Age).Set($"D{6 + i}", trees[i].Yield).Set($"E{6 + i}", trees[i].Profit);
            return b;
        }
        var b = Orchard();
        // The criteria are cells of the sheet: where an array stands there Excel gives #VALUE! (Excel for Mac 16.118).
        // K moves the array written last in a formula into spare cells and writes their address in its place.
        int spare = 60;
        string K(string formula) => Block(b, formula, ref spare);

        // ---- the answers Excel's documentation gives, each also worked out by hand ----
        b.IsNumber("""=DCOUNT(A5:E11,"Age",A1:F2)""", 1); b.IsNumber("""=DCOUNTA(A5:E11,"Profit",A1:F2)""", 1);
        b.IsNumber("""=DMAX(A5:E11,"Profit",A1:F3)""", 96); b.IsNumber("""=DMIN(A5:E11,"Profit",A1:B2)""", 75);
        b.IsNumber("""=DSUM(A5:E11,"Profit",A1:A2)""", 225); b.IsNear("""=DSUM(A5:E11,"Profit",A1:F3)""", 247.8, 1e-15);
        b.IsNumber("""=DPRODUCT(A5:E11,"Yield",A1:B2)""", 140); b.IsNumber("""=DAVERAGE(A5:E11,"Yield",A1:B2)""", 12); b.IsNumber("=DAVERAGE(A5:E11,3,A5:E11)", 13);
        // the yields of the apple and pear trees: 14, 10, 10, 8, 6 (R: sd, var, and both with the divisor n)
        b.IsNear("""=DSTDEV(A5:E11,"Yield",A1:A3)""", 2.9664793948382653, 1e-15); b.IsNear("""=DSTDEVP(A5:E11,"Yield",A1:A3)""", 2.6532998322843202, 1e-15);
        b.IsNear("""=DVAR(A5:E11,"Yield",A1:A3)""", 8.8, 1e-15); b.IsNear("""=DVARP(A5:E11,"Yield",A1:A3)""", 7.04, 1e-15);
        b.IsError("""=DGET(A5:E11,"Yield",A1:A3)""", ErrorCode.Num);
        // DGET's own page: apple trees between 10 and 16 high, and pear trees over 12 high, are one tree
        string[] heads = ["Tree", "Height", "Age", "Yield", "Profit", "Height"];
        for (int c = 0; c < 6; c++) b.Set($"{(char)('H' + c)}1", heads[c]);
        b.Set("H2", "=Apple").Set("I2", ">10").Set("M2", "<16").Set("H3", "=Pear").Set("I3", ">12");
        b.IsNumber("""=DGET(A5:E11,"Yield",H1:M3)""", 10);

        // ---- the field: its place, its name in any case, a cell that holds either, or left out ----
        b.IsNumber("=DSUM(A5:E11,5,A1:A2)", 225); b.IsNumber("""=DSUM(A5:E11,"profit",A1:A2)""", 225); b.IsNumber("=DSUM(A5:E11,E5,A1:A2)", 225); b.IsNumber(K("=DSUM(A5:E11,TRUE,{\"Height\";13})"), 0);
        b.IsText(K("""=DGET(A5:E11,1,{"Height";13})"""), "Cherry"); b.IsNumber("=DSUM(A5:E11,4.9999999999,A1:A2)", 225);
        b.IsNumber("=DCOUNT(A5:E11,,A1:A2)", 3); b.IsNumber("=DCOUNTA(A5:E11,,A1:A3)", 5); b.IsError("=DSUM(A5:E11,,A1:A2)", ErrorCode.Value);
        b.IsError("""=DSUM(A5:E11,"Nothing",A1:A2)""", ErrorCode.Value); b.IsError("=DSUM(A5:E11,6,A1:A2)", ErrorCode.Value); b.IsError("=DSUM(A5:E11,0,A1:A2)", ErrorCode.Value);
        b.IsError("=DSUM(A5:E11,D5:E5,A1:A2)", ErrorCode.Value); b.IsError("=DSUM(A5:E11,1/0,A1:A2)", ErrorCode.Div0);
        b.IsNumber("""=SUM(DSUM(A5:E11,{"Profit","Yield"},A1:A2))""", 255);

        // ---- criteria: text without a comparison matches the values that begin with it; rows are alternatives ----
        b.IsNumber(K("""=DCOUNTA(A5:E11,"Tree",{"Tree";"App"})"""), 3); b.IsNumber(K("""=DCOUNTA(A5:E11,"Tree",{"Tree";"p"})"""), 2); b.IsNumber(K("""=DCOUNTA(A5:E11,"Tree",{"Tree";"=App"})"""), 0);
        b.IsNumber(K("""=DCOUNTA(A5:E11,"Tree",{"Tree";"*r*"})"""), 3); b.IsNumber(K("""=DCOUNTA(A5:E11,"Tree",{"Tree";"<>Apple"})"""), 3); b.IsNumber(K("""=DCOUNTA(A5:E11,"Tree",{"Tree";"?ear"})"""), 2);
        b.IsNumber(K("""=DCOUNT(A5:E11,"Age",{"Height";">=13"})"""), 3); b.IsNumber(K("""=DCOUNT(A5:E11,"Age",{"Height";13})"""), 1); b.IsNumber(K("""=DCOUNT(A5:E11,"Age",{"Height";"13"})"""), 1);
        b.IsNumber(K("""=DCOUNT(A5:E11,"Age",{"Height","Height";">9","<14"})"""), 2); b.IsNumber(K("""=DSUM(A5:E11,"Yield",{"Tree";"=Apple";"=Cherry"})"""), 39);
        b.Set("O1", "Tree").Set("P1", "Age").Set("O2", "=Apple").Set("P2", ">10").Set("O3", "=Cherry");
        b.IsNumber("""=DSUM(A5:E11,"Yield",O1:P3)""", 33);
        // a row with nothing in it passes every record, and so does the first row past the cells in use
        b.IsNear("""=DSUM(A5:E11,"Profit",O1:P4)""", 502.8, 1e-15); b.IsNumber("""=DCOUNT(A5:E11,"Age",O1:P9)""", 6);
        // under a header that names no field only TRUE holds: a test that a formula works out
        b.IsNumber(K("""=DCOUNT(A5:E11,"Age",{"Chosen";TRUE})"""), 6); b.IsNumber(K("""=DCOUNT(A5:E11,"Age",{"Chosen";FALSE})"""), 0); b.IsNumber(K("""=DCOUNT(A5:E11,"Age",{"Chosen";"abc"})"""), 0);
        b.IsNumber(K("""=DCOUNT(A5:E11,"Age",{"Tree","Chosen";"=Apple",TRUE})"""), 3); b.IsNumber(K("""=DCOUNT(A5:E11,"Age",{"Tree","Chosen";"=Apple",FALSE})"""), 0);
        // a database or criteria without a row under the headers
        b.IsError("""=DSUM(A5:E5,"Profit",A1:A2)""", ErrorCode.Value); b.IsError("""=DSUM(A5:E11,"Profit",A1:F1)""", ErrorCode.Value);
        // an array or one value as the database or as the criteria: #VALUE! (an array written as the database Excel does not take at all)
        b.IsError("""=DSUM({"a","b";1,2;3,4},"b",A1:A2)""", ErrorCode.Value); b.IsError("""=DSUM(A5:E11,"Profit",{"Tree";"=Apple"})""", ErrorCode.Value);
        b.IsError("""=DCOUNT(A5:E11,"Age",5)""", ErrorCode.Value); b.IsError("""=DCOUNT(5,1,A1:A2)""", ErrorCode.Value); b.IsError("""=DMAX(A5:E11*1,"Profit",A1:A2)""", ErrorCode.Value);
        // none selected, and one
        b.Set("A40", "a").Set("B40", "b").Set("A41", 1).Set("B41", 2).Set("A42", 3).Set("B42", 4);
        b.IsNumber(K("""=DSUM(A40:B42,"b",{"a";">0"})"""), 6); b.IsNumber(K("""=DMAX(A40:B42,2,{"a";1})"""), 2); b.IsNumber(K("""=DMIN(A40:B42,2,{"a";9})"""), 0);
        b.IsError(K("""=DAVERAGE(A40:B42,2,{"a";9})"""), ErrorCode.Div0); b.IsError(K("""=DVAR(A40:B42,2,{"a";1})"""), ErrorCode.Div0);
        b.IsNumber(K("""=DVARP(A40:B42,2,{"a";1})"""), 0); b.IsNumber(K("""=DPRODUCT(A40:B42,2,{"a";9})"""), 0);

        // ---- an error among the selected values is the answer; DCOUNT passes over it, DCOUNTA counts it, DGET gives it ----
        b.Set("A20", "k").Set("B20", "v").Set("A21", 1).Set("B21", 5).Set("A22", 1).F("B22", "=1/0").Set("A23", 2).Set("B23", 7).Set("A24", 3);
        b.IsError(K("""=DSUM(A20:B24,"v",{"k";1})"""), ErrorCode.Div0); b.IsNumber(K("""=DCOUNT(A20:B24,"v",{"k";1})"""), 1); b.IsNumber(K("""=DCOUNTA(A20:B24,"v",{"k";1})"""), 2);
        b.IsNumber(K("""=DSUM(A20:B24,"v",{"k";2})"""), 7); b.IsNumber(K("""=DGET(A20:B24,"v",{"k";2})"""), 7); b.IsError(K("""=DGET(A20:B24,"v",{"k";9})"""), ErrorCode.Value);
        b.IsError(K("""=DGET(A20:B24,"v",{"k";1})"""), ErrorCode.Num); b.IsError(K("""=DGET(A20:B24,"v",{"k";3})"""), ErrorCode.Value); b.IsError(K("""=DGET(A20:B24,"v",{"k";"<2"})"""), ErrorCode.Num);
        b.IsNumber(K("""=DCOUNTA(A20:B24,"v",{"k";3})"""), 0); b.IsNumber(K("""=DCOUNT(A20:B24,,{"k";3})"""), 1);

        // ---- the mean is the mean of the true total: that of 0.1, 0.2 and -0.3 is nothing, whatever the doubles leave of it ----
        b.Set("A30", "x").Set("A31", 0.1).Set("A32", 0.2).Set("A33", -0.3).Set("B30", "x").Set("B31", 1e16).Set("B32", 1).Set("B33", -1e16);
        b.IsNumber(K("""=DAVERAGE(A30:A33,1,{"x";"<>9"})"""), 0); b.IsNumber("""=AVERAGEIF(A31:A33,"<>9")""", 0); b.IsNumber("""=AVERAGEIFS(A31:A33,A31:A33,"<>9")""", 0);
        b.IsNumber(K("""=DAVERAGE(B30:B33,1,{"x";"<>9"})"""), 1.0 / 3); b.IsNumber("""=AVERAGEIF(B31:B33,"<>9")""", 1.0 / 3); b.IsNumber("""=AVERAGEIFS(B31:B33,B31:B33,"<>9")""", 1.0 / 3);
        b.Set("C30", "x");
        for (int i = 31; i <= 37; i++) b.Set($"C{i}", 0.1);
        b.IsNumber(K("""=DAVERAGE(C30:C37,1,{"x";">0"})"""), 0.1); b.IsNumber(K("""=DSTDEV(C30:C37,1,{"x";">0"})"""), 0);

        // ---- a test that some region would read as a date, a time or a number is not guessed at ----
        b.IsError(K("""=DSUM(A5:E11,"Profit",{"Tree";"1/2"})"""), ErrorCode.Unsupported); b.IsError(K("""=DSUM(A5:E11,"Profit",{"Height";">1/2"})"""), ErrorCode.Unsupported);
        b.IsError(K("""=DCOUNT(A5:E11,"Age",{"Height";"12:00"})"""), ErrorCode.Unsupported);

        // ---- saved answers: the same, the same but for the last digits, and another ----
        var saved = Orchard();
        saved.Set("S1", "Height").Set("S2", 13);
        saved.Saved("H5", """DSUM(A5:E11,"Profit",A1:A2)""", Value.Num(225)).Saved("H6", """DAVERAGE(A5:E11,"Profit",A1:A3)""", Value.Num(79.56000000000002))
             .Saved("H7", """DSTDEV(A5:E11,"Yield",A1:A3)""", Value.Num(2.96647939483828)).Saved("H8", """DGET(A5:E11,"Tree",S1:S2)""", Value.Str("Cherry"));
        T.Same(saved.W.VerifySaved().Count, 0, "saved answers of the database functions agree, a mean and a deviation in all but their last digits");
        foreach (string cell in new[] { "H5", "H6", "H7", "H8" }) T.True(saved.Usable(cell), $"{cell}: a saved database answer that agrees is usable");
        var other = Orchard();
        other.Set("S1", "Height").Set("S2", 13);
        other.Saved("H5", """DSUM(A5:E11,"Profit",A1:A2)""", Value.Num(226)).Saved("H6", """DAVERAGE(A5:E11,"Profit",A1:A3)""", Value.Num(79.57))
             .Saved("H7", """DGET(A5:E11,"Tree",S1:S2)""", Value.Str("Apple"));
        T.Same(other.W.VerifySaved().Count, 3, "another total, another mean and another tree are differences");
        foreach (string cell in new[] { "H5", "H6", "H7" }) T.True(!other.Usable(cell) && other.State(cell).Held, $"{cell}: a saved database answer that differs is on hold");

        // ---- a value for viewing only anywhere in the database or the criteria makes the answer one too ----
        var view = Orchard();
        view.F("D11", "=6+0*BESSELJ(1,1)").F("H5", """=DSUM(A5:E11,"Yield",A1:A2)""").F("H6", """=DSUM(A5:E11,"Profit",A1:A3)""").F("H7", """=DCOUNT(A5:E11,,A1:A2)""");
        view.Calc();
        T.Same(view.V("H5").Number, 30.0, "the total is worked out all the same");
        foreach (string cell in new[] { "H5", "H6", "H7" }) T.True(!view.Usable(cell) && view.State(cell).Preview, $"{cell}: a database with a viewing-only value gives a viewing-only answer");
        var test = Orchard();
        test.F("B2", "=\">\"&(10+0*BESSELJ(1,1))").F("H5", """=DSUM(A5:E11,"Yield",A1:B2)""").F("H6", """=DSUM(A5:E11,"Yield",A1:A2)""");
        test.Calc();
        T.Same(test.V("H5").Number, 24.0, "the criteria may be worked out by formulas");
        T.True(!test.Usable("H5") && test.State("H5").Preview, "criteria with a viewing-only value give a viewing-only answer");
        T.True(test.Usable("H6"), "criteria that do not take in that cell are not touched by it");
    }

    static void NumbersAsText()
    {
        var b = new Book();
        // FIXED and DOLLAR, with the marks of English. The examples of Excel's documentation first.
        b.IsText("=FIXED(1234.567,1)", "1,234.6"); b.IsText("=FIXED(1234.567,-1)", "1,230"); b.IsText("=FIXED(-1234.567,-1,TRUE)", "-1230"); b.IsText("=FIXED(44.332)", "44.33");
        b.IsText("=DOLLAR(1234.567,2)", "$1,234.57"); b.IsText("=DOLLAR(1234.567,-2)", "$1,200"); b.IsText("=DOLLAR(-1234.567,-2)", "($1,200)"); b.IsText("=DOLLAR(-0.123,4)", "($0.1230)");
        b.IsText("=DOLLAR(99.888)", "$99.89");
        // Halves go away from zero on the number as it is written; an amount rounded to nothing loses its minus, but keeps its brackets.
        b.IsText("=FIXED(1.005,2)", "1.01"); b.IsText("=FIXED(2.675,2)", "2.68"); b.IsText("=FIXED(-0.5,0)", "-1"); b.IsText("=FIXED(-0.001,2)", "0.00"); b.IsText("=DOLLAR(-0.001,2)", "($0.00)");
        // Fifteen figures and zeros after them; decimals left out between the commas are two for FIXED and none for DOLLAR.
        b.IsText("=FIXED(2^60,0,TRUE)", "1152921504606850000"); b.IsText("=FIXED(1/3,20)", "0.33333333333333300000"); b.IsText("=FIXED(1234.567,,TRUE)", "1234.57"); b.IsText("=DOLLAR(1234.567,)", "$1,235");
        b.IsText("=FIXED(1234.567,-400)", "0"); b.IsNumber("=ROUND(1234.567,-400)", 0); b.IsNumber("=ROUNDDOWN(-1234.567,-400)", 0); b.IsError("=ROUNDUP(1234.567,-400)", ErrorCode.Num);
        // No more than 127 decimals and 255 characters.
        b.IsNumber("=LEN(FIXED(1,127))", 129); b.IsError("=FIXED(1,128)", ErrorCode.Value); b.IsNumber("=LEN(FIXED(1E+191,0))", 255); b.IsError("=FIXED(1E+192,0)", ErrorCode.Value);
        b.IsNumber("=LEN(DOLLAR(1E+189,0))", 254); b.IsError("=DOLLAR(1E+190,0)", ErrorCode.Value); b.IsNumber("=LEN(DOLLAR(-1E+188,0))", 254); b.IsError("=DOLLAR(-1E+189,0)", ErrorCode.Value);
        b.IsError("""=FIXED("abc")""", ErrorCode.Value); b.IsError("=FIXED(1,200,#N/A)", ErrorCode.NA); b.IsError("""=FIXED(1,2,"x")""", ErrorCode.Value);

        // NUMBERVALUE with the marks the formula names: the two examples of Excel's documentation, then the rules.
        b.IsNumber("""=NUMBERVALUE("2.500,27",",",".")""", 2500.27); b.IsNumber("""=NUMBERVALUE("3.5%")""", 0.035);
        b.IsNumber("""=NUMBERVALUE(" 1 2 3 ")""", 123); b.IsNumber("""=NUMBERVALUE("")""", 0); b.IsNumber("""=NUMBERVALUE("12%%")""", 0.0012); b.IsNumber("""=NUMBERVALUE("1 234,5",","," ")""", 1234.5);
        b.IsNumber("""=NUMBERVALUE("1,,2",".",",")""", 12); b.IsNumber("""=NUMBERVALUE("-,5",",")""", -0.5); b.IsNumber("""=NUMBERVALUE("1x234y5","y","x")""", 1234.5);
        b.IsError("""=NUMBERVALUE("1.2,3",".",",")""", ErrorCode.Value); b.IsError("""=NUMBERVALUE("1.5",".",".")""", ErrorCode.Value); b.IsError("""=NUMBERVALUE("1.5","",",")""", ErrorCode.Value);
        b.IsError("""=NUMBERVALUE("1.2.3",".")""", ErrorCode.Value); b.IsError("""=NUMBERVALUE("abc")""", ErrorCode.Value); b.IsNumber("""=NUMBERVALUE("%")""", 0);
        // A mark that the formula does not name is the region's own: never guessed at.
        b.IsError("""=NUMBERVALUE("1,234.5")""", ErrorCode.Unsupported); b.IsError("""=NUMBERVALUE(1234.5,",")""", ErrorCode.Unsupported); b.IsError("""=NUMBERVALUE("1.234,5",",")""", ErrorCode.Unsupported);
        b.IsError("""=NUMBERVALUE("$5")""", ErrorCode.Unsupported); b.IsError("""=NUMBERVALUE("1/2")""", ErrorCode.Unsupported);

        // BAHTTEXT: the example of Excel's documentation, then the rules of Thai numbers (ten, twenty, a final one, millions) and of the hundredths.
        b.IsText("=BAHTTEXT(1234)", "หนึ่งพันสองร้อยสามสิบสี่บาทถ้วน");
        b.IsText("=BAHTTEXT(0)", "ศูนย์บาทถ้วน"); b.IsText("=BAHTTEXT(1)", "หนึ่งบาทถ้วน"); b.IsText("=BAHTTEXT(10)", "สิบบาทถ้วน"); b.IsText("=BAHTTEXT(11)", "สิบเอ็ดบาทถ้วน");
        b.IsText("=BAHTTEXT(21)", "ยี่สิบเอ็ดบาทถ้วน"); b.IsText("=BAHTTEXT(101)", "หนึ่งร้อยเอ็ดบาทถ้วน"); b.IsText("=BAHTTEXT(1000000)", "หนึ่งล้านบาทถ้วน"); b.IsText("=BAHTTEXT(1000001)", "หนึ่งล้านเอ็ดบาทถ้วน");
        b.IsText("=BAHTTEXT(0.25)", "ยี่สิบห้าสตางค์"); b.IsText("=BAHTTEXT(1.5)", "หนึ่งบาทห้าสิบสตางค์"); b.IsText("=BAHTTEXT(-1)", "ลบหนึ่งบาทถ้วน"); b.IsText("=BAHTTEXT(0.995)", "หนึ่งบาทถ้วน");

        b.F("A1", "=FIXED(1234.567,1)").F("A2", "=DOLLAR(5)").F("A3", """=NUMBERVALUE("1,5",",")""").F("A4", "=BAHTTEXT(5)").F("A5", "=LEN(A1)+A3");
        b.Calc();
        foreach (string cell in new[] { "A1", "A2", "A3", "A4", "A5" })
            T.True(!b.Usable(cell) && b.State(cell).Preview, $"{cell}: for viewing only, as TEXT and VALUE are, until the engine is told the region");

        // A file from another region's Excel holds that region's marks: its text stays as the file has it.
        var other = new Book();
        other.W.BeginLoad();
        other.Saved("A1", "=DOLLAR(5)", Value.Str("£5.00"));
        other.Saved("A2", "=FIXED(1234.5)", Value.Str("1.234,50"));
        other.Saved("A3", "=FIXED(1234.5)", Value.Str("1,234.50"));
        other.W.EndLoad();
        int differences = other.W.VerifySaved().Count;
        other.Text("A1", "£5.00"); other.Text("A2", "1.234,50"); other.Text("A3", "1,234.50");
        T.Same(differences, 2, "the two texts with another region's marks are differences");
        T.True(other.State("A1").Held && other.State("A2").Held && !other.Usable("A1") && !other.Usable("A2"), "and are on hold, as the file has them");
        T.True(!other.State("A3").Held && other.State("A3").Preview && !other.Usable("A3"), "the same text as here is no difference, and stays for viewing only");

        // Excel's functions that the engine knows and leaves alone: none is in the table, and a formula that uses one is not calculated.
        T.Same(FunctionTable.NotHere.Count, 19, "the functions left alone on purpose");
        foreach (string name in FunctionTable.NotHere.Keys)
        {
            T.True(FunctionTable.Find(name) == null, $"{name} is not in the table of functions");
            b.IsError($"={name}(1)", ErrorCode.Unsupported);
        }
        // Not calculated is no error for IFERROR to replace.
        b.IsError("""=IFERROR(CUBEVALUE("a","b"),7)""", ErrorCode.Unsupported); b.IsError("""=IFNA(RTD("a","","b"),7)""", ErrorCode.Unsupported);
        // A file's results for them stay as the file has them, for viewing only, and are no differences.
        var file = new Book();
        file.W.BeginLoad();
        file.Set("A1", 2);
        file.Saved("B1", """=INFO("numfile")""", Value.Num(45292));
        file.Saved("B2", """=CUBEVALUE("Sales","[Measures].[Profit]")""", Value.Num(1234.5));
        file.Saved("B3", "=B1+A1", Value.Num(45294));
        file.Saved("B4", """=WEBSERVICE("https://example.invalid")""", Value.Str("as it was"));
        file.W.EndLoad();
        T.Same(file.W.VerifySaved().Count, 0, "results of functions left alone are not differences");
        file.Number("B1", 45292); file.Number("B2", 1234.5); file.Number("B3", 45294); file.Text("B4", "as it was");
        foreach (string cell in new[] { "B1", "B2", "B3", "B4" })
            T.True(file.State(cell).Preview && !file.State(cell).Held && !file.Usable(cell), $"{cell}: the file's result stays, for viewing only");
    }

    static void Subtotals()
    {
        // Excel's documented examples.
        var b = new Book();
        b.Set("A2", 120).Set("A3", 10).Set("A4", 150).Set("A5", 23);
        b.IsNumber("=SUBTOTAL(9,A2:A5)", 303); b.IsNumber("=SUBTOTAL(1,A2:A5)", 75.75);
        b.F("C1", "=SUBTOTAL(9,A2:A5)").F("C2", "=AGGREGATE(9,4,A2:A5)");
        b.Calc();
        T.True(b.Usable("C1") && b.Usable("C2"), "both are on the checked list");
        var d = new Book();
        d.F("A1", "=1/0").Set("A2", 72).Set("A3", 30).F("A4", "=SQRT(-1)").Set("A5", 31).Set("A6", 96).Set("A7", 32).Set("A8", 81).Set("A9", 33).Set("A10", 53).Set("A11", 34);
        double[] second = [82, 65, 95, 63, 53, 71, 55, 83, 100, 91, 89];
        for (int i = 0; i < second.Length; i++) d.Set("B" + (i + 1), second[i]);
        d.IsNumber("=AGGREGATE(4,6,A1:A11)", 96); d.IsNumber("=AGGREGATE(14,6,A1:A11,3)", 72); d.IsError("=AGGREGATE(15,6,A1:A11)", ErrorCode.Value);
        d.IsNumber("=AGGREGATE(12,6,A1:A11,B1:B11)", 68); d.IsError("=MAX(A1:A2)", ErrorCode.Div0);
        // Where errors are not left out, the first one met is the answer; the counts come before it.
        d.IsError("=AGGREGATE(4,4,A1:A11)", ErrorCode.Div0); d.IsError("=SUBTOTAL(4,A1:A11)", ErrorCode.Div0); d.IsError("=AGGREGATE(9,0,A4:A11,A1:A3)", ErrorCode.Num);
        d.IsNumber("=SUBTOTAL(2,A1:A11)", 9); d.IsNumber("=SUBTOTAL(3,A1:A11)", 11); d.IsNumber("=AGGREGATE(2,6,A1:A11)", 9); d.IsNumber("=AGGREGATE(3,6,A1:A11)", 9);

        // Each function number is the plain function of its name where nothing is left out.
        var n = new Book();
        double[] xs = [74.5, 75.1, 74.9, 75.3, 74.7, 75.5, 74.1, 75.9, 74.9];
        for (int i = 0; i < xs.Length; i++) n.Set("A" + (i + 1), xs[i]);
        string[] plain = ["AVERAGE", "COUNT", "COUNTA", "MAX", "MIN", "PRODUCT", "STDEV.S", "STDEV.P", "SUM", "VAR.S", "VAR.P", "MEDIAN", "MODE.SNGL"];
        for (int f = 1; f <= 13; f++)
        {
            Value want = n.Eval($"={plain[f - 1]}(A1:A9)");
            var asked = new List<string> { $"=AGGREGATE({f},0,A1:A9)", $"=AGGREGATE({f},7,A1:A9)" };
            if (f <= 11) { asked.Add($"=SUBTOTAL({f},A1:A9)"); asked.Add($"=SUBTOTAL({100 + f},A1:A9)"); }
            foreach (string formula in asked)
            {
                Value got = n.Eval(formula);
                T.True(want.IsNumber && got.IsNumber && got.Number == want.Number, $"{formula}: expected {Book.Show(want)}, got {Book.Show(got)}");
            }
        }
        foreach (var (f, k, name) in new[] { (14, "2", "LARGE"), (15, "2", "SMALL"), (16, "0.3", "PERCENTILE.INC"), (17, "1", "QUARTILE.INC"), (18, "0.3", "PERCENTILE.EXC"), (19, "1", "QUARTILE.EXC") })
        {
            Value want = n.Eval($"={name}(A1:A9,{k})"), got = n.Eval($"=AGGREGATE({f},4,A1:A9,{k})");
            T.True(want.IsNumber && got.IsNumber && got.Number == want.Number, $"AGGREGATE({f}): expected {Book.Show(want)}, got {Book.Show(got)}");
        }
        // The function numbers and options that Excel has not, and what is no reference.
        foreach (string formula in (string[])["=SUBTOTAL(0,A1:A9)", "=SUBTOTAL(12,A1:A9)", "=SUBTOTAL(100,A1:A9)", "=SUBTOTAL(112,A1:A9)", "=AGGREGATE(0,0,A1:A9)", "=AGGREGATE(20,0,A1:A9)",
                     "=AGGREGATE(9,8,A1:A9)", "=AGGREGATE(9,-1,A1:A9)", "=SUBTOTAL(9,5)", "=AGGREGATE(9,0,{1,2,3})", "=AGGREGATE(14,0,A1:A9)", "=AGGREGATE(14,0,A1:A9,1,2)"])
            n.IsError(formula, ErrorCode.Value);
        n.IsError("=AGGREGATE(14,0,A1:A9,)", ErrorCode.Num);          // a place left empty is 0
        // Functions 14 to 19 take an array worked out in the formula, and several places at once.
        n.IsNumber("=AGGREGATE(14,6,A1:A9/(A1:A9<75),1)", 74.9); n.IsNear("=SUM(AGGREGATE(15,6,A1:A9,{1,2}))", 148.6, 1e-15); n.IsError("=AGGREGATE(14,4,A1:A9/(A1:A9<75),1)", ErrorCode.Div0);
        // So they do in a formula that is not an array formula, which is how such formulas are written.
        var o = new Book();
        for (int i = 0; i < 5; i++) { o.Set("A" + (i + 1), i + 1); o.Set("B" + (i + 1), i % 2 == 0 ? "x" : "y"); }
        o.S.LoadFormula(0, 3, """=AGGREGATE(15,6,A1:A5/(B1:B5="y"),1)""", default, hasSaved: false, held: false, FormulaKind.Ordinary);
        o.S.LoadFormula(1, 3, """=AGGREGATE(14,6,A1:A5/(B1:B5="x"),2)""", default, hasSaved: false, held: false, FormulaKind.Ordinary);
        o.S.LoadFormula(2, 3, "=AGGREGATE(9,4,A1:A5)", default, hasSaved: false, held: false, FormulaKind.Ordinary);
        o.Calc();
        o.Number("D1", 2); o.Number("D2", 3); o.Number("D3", 15);

        // A total leaves out every cell whose formula calls SUBTOTAL or AGGREGATE anywhere; AGGREGATE's options 4 to 7 count them.
        var t = new Book();
        t.Set("A1", 1).Set("A2", 2).Set("A3", 3).F("A4", "=SUBTOTAL(9,A1:A3)").Set("A5", 4).Set("A6", 5).F("A7", "=IF(TRUE,AGGREGATE(9,4,A5:A6))+0").F("A8", "=SUM(A1:A3)");
        t.IsNumber("=SUBTOTAL(9,A1:A8)", 21); t.IsNumber("=SUM(A1:A8)", 36); t.IsNumber("=AGGREGATE(9,0,A1:A8)", 21); t.IsNumber("=AGGREGATE(9,3,A1:A8)", 21);
        t.IsNumber("=AGGREGATE(9,4,A1:A8)", 36); t.IsNumber("=AGGREGATE(9,7,A1:A8)", 36); t.IsNumber("=SUBTOTAL(3,A1:A8)", 6); t.IsNumber("=AGGREGATE(3,5,A1:A8)", 8);
        // A formula that stops calling them is counted again, and left out again when it calls one again.
        t.F("C1", "=SUBTOTAL(9,A1:A8)");
        t.Calc(); t.Number("C1", 21);
        t.F("A4", "=SUM(A1:A3)");
        t.Calc(); t.Number("C1", 27);
        t.F("A4", "=SUBTOTAL(9,A1:A3)");
        t.Calc(); t.Number("C1", 21);

        // Which rows are hidden the engine is told. Until then a formula that turns on it is not calculated.
        var w = new Workbook();
        var s = w.AddSheet("Sheet1");
        for (int r = 0; r < 6; r++) s.SetNumber(r, 0, r + 1);
        s.SetFormula(0, 2, "=SUBTOTAL(9,A1:A6)"); s.SetFormula(1, 2, "=SUBTOTAL(109,A1:A6)"); s.SetFormula(2, 2, "=AGGREGATE(9,5,A1:A6)"); s.SetFormula(3, 2, "=AGGREGATE(9,4,A1:A6)");
        s.SetFormula(4, 2, "=SUM(A1:A6)");
        void Shows(string what, int col, params double[] expected)
        {
            w.Recalculate();
            for (int r = 0; r < expected.Length; r++)
            {
                Value v = s.GetValue(r, col);
                if (double.IsNaN(expected[r])) T.True(v.Error == ErrorCode.Unsupported, $"{what}: row {r + 1} is not calculated, got {Book.Show(v)}");
                else T.True(v.IsNumber && v.Number == expected[r], $"{what}: row {r + 1} expected {expected[r]}, got {Book.Show(v)}");
            }
        }
        Shows("not told", 2, double.NaN, double.NaN, double.NaN, 21, 21);
        T.True(!s.HiddenRowsKnown && w.NotCalculated.Any(reason => reason.Contains("hidden rows")), "the workbook says why");
        s.SetHiddenRows([(1, 1), (3, 4)], filtered: false);
        Shows("rows 2, 4 and 5 hidden by hand", 2, 21, 10, 10, 21, 21);
        s.SetHiddenRows([(3, 4), (1, 1)], filtered: true);
        Shows("the same rows, with a filter at work", 2, 10, 10, 10, 21, 21);
        T.Same(w.Recalculate(), 0, "nothing changed, nothing worked out");
        s.SetHiddenRows([(1, 1), (3, 3), (4, 4)], filtered: true);
        T.Same(w.Recalculate(), 0, "the same rows told again change nothing");
        s.SetHiddenRows([], filtered: false);
        Shows("no row hidden", 2, 21, 21, 21, 21, 21);
        // Rows put in or taken out, and either taken back: only the worksheet's keeper knows which rows are hidden now.
        s.SetHiddenRows([(1, 1)], filtered: false);
        Shows("row 2 hidden", 2, 21, 19, 19, 21, 21);
        T.True(w.InsertRows(s, 5, 1) == null, "a row put in");
        Shows("after a row was put in", 2, double.NaN, double.NaN, double.NaN, 21, 21);
        s.SetHiddenRows([(1, 1)], filtered: false);
        Shows("told again", 2, 21, 19, 19, 21, 21);
        T.True(w.UndoStructure(s) == null, "the row taken back");
        Shows("after the row was taken back", 2, double.NaN, double.NaN, double.NaN, 21, 21);
        s.SetHiddenRows([(1, 1)], filtered: false);
        T.True(w.InsertColumns(s, 0, 1) == null, "a column put in");
        Shows("a column put in moves no row", 3, 21, 19, 19, 21, 21);
        T.True(s.HiddenRowsKnown, "and the hidden rows stay known");

        // An error of Excel's can be left out; a cell this engine did not work out never is.
        var e = new Book();
        e.Set("A1", 1).F("A2", "=1/0").Set("A3", 3).F("A4", """=INFO("system")""");
        e.IsNumber("=AGGREGATE(9,6,A1:A3)", 4); e.IsError("=AGGREGATE(9,6,A1:A4)", ErrorCode.Unsupported); e.IsError("=AGGREGATE(3,6,A1:A4)", ErrorCode.Unsupported);
        e.IsError("=SUBTOTAL(3,A1:A4)", ErrorCode.Unsupported);
        // What a function hands on is a reference still, of one cell too.
        e.IsNumber("=SUBTOTAL(9,INDEX(A1:A3,1))", 1); e.IsError("=SUBTOTAL(9,INDEX(A1:A3,0))", ErrorCode.Div0);
    }

    static void CellFacts()
    {
        var b = new Book();
        b.Set("A1", 5).Set("A2", "text").F("A3", "=A1*2").Set("A4", true);
        b.IsText("""=CELL("address",B7)""", "$B$7"); b.IsNumber("""=CELL("row",B7)""", 7); b.IsNumber("""=CELL("col",B7)""", 2); b.IsText("""=CELL("ADDRESS",C3:D9)""", "$C$3");
        b.IsText("""=CELL("address",XFD1048576)""", "$XFD$1048576");
        b.IsNumber("""=CELL("contents",A3)""", 10); b.IsText("""=CELL("contents",A2)""", "text"); b.IsText("""=CELL("type",A1)""", "v"); b.IsText("""=CELL("type",A2)""", "l");
        b.IsText("""=CELL("type",A9)""", "b"); b.IsText("""=CELL("type",A4)""", "v"); b.IsError("""=CELL("nothing",A1)""", ErrorCode.Value); b.IsError("""=CELL("row",5)""", ErrorCode.Value);
        b.IsError("""=CELL("row",)""", ErrorCode.Value);
        // What the engine is not told it does not make up.
        foreach (string kind in (string[])["filename", "format", "color", "parentheses", "prefix", "protect", "width"]) b.IsError($"""=CELL("{kind}",A1)""", ErrorCode.Unsupported);
        b.IsError("""=CELL("row")""", ErrorCode.Unsupported);
        b.W.AddSheet("Other");
        b.IsError("""=CELL("address",Other!B2)""", ErrorCode.Unsupported); b.IsNumber("""=CELL("row",Other!B2)""", 2);
        b.IsNumber("""=CELL("row",INDEX(A1:A3,2))""", 2);
        b.IsText("=FORMULATEXT(A3)", "=A1*2"); b.IsError("=FORMULATEXT(A1)", ErrorCode.NA); b.IsError("=FORMULATEXT(5)", ErrorCode.NA); b.IsError("=FORMULATEXT(1/0)", ErrorCode.Div0);
        // INFO tells of the computer and of the copy of Excel: left alone on purpose.
        b.IsError("""=INFO("system")""", ErrorCode.Unsupported);
        T.True(FunctionTable.NotHere.ContainsKey("INFO") && FunctionTable.Find("INFO") == null, "INFO is left alone on purpose");

        // The contents and the text follow the cell, and its address follows the rows.
        b.F("C1", """=CELL("contents",A3)""").F("C2", "=FORMULATEXT(A3)").F("C3", """=CELL("address",A3)""").F("C4", """=CELL("row",A3)""");
        b.Calc();
        b.Number("C1", 10); b.Text("C2", "=A1*2"); b.Text("C3", "$A$3"); b.Number("C4", 3);
        b.Set("A1", 7);
        b.Calc(); b.Number("C1", 14);
        b.F("A3", "=A1*3");
        b.Calc(); b.Text("C2", "=A1*3"); b.Number("C1", 21);
        foreach (string cell in (string[])["C1", "C2", "C3", "C4"]) T.True(!b.Usable(cell) && b.State(cell).Preview, $"{cell}: off the checked list, for viewing only");
        T.True(b.W.InsertRows(b.S, 0, 2) == null, "two rows put in above");
        b.Calc();
        b.Number("C3", 21); b.Text("C4", "=A3*3"); b.Text("C5", "$A$5"); b.Number("C6", 5);

        // An old array formula shows in braces from every cell of its range; a cell that a new one fills shows none.
        var k = new Book();
        k.Set("A1", 1).Set("A2", 2).Set("A3", 3);
        k.S.LoadFormula(0, 3, "=A1:A3*2", default, hasSaved: false, held: false, FormulaKind.Fixed, 3, 1);
        k.F("F1", "=A1:A3*2").F("H1", "=FORMULATEXT(H1)").F("H2", "=LEN(FORMULATEXT(H2))");
        k.Calc();
        k.IsText("=FORMULATEXT(D1)", "{=A1:A3*2}"); k.IsText("=FORMULATEXT(D3)", "{=A1:A3*2}"); k.IsText("=FORMULATEXT(F1)", "=A1:A3*2"); k.IsError("=FORMULATEXT(F2)", ErrorCode.NA);
        // A formula may ask for its own text: that is no circle.
        k.Text("H1", "=FORMULATEXT(H1)"); k.Number("H2", "=LEN(FORMULATEXT(H2))".Length);
        // Several cells: an array formula has them all, a formula that is not one is not calculated.
        k.IsNumber("=SUM(LEN(FORMULATEXT(D1:D3)))", 30);
        k.S.LoadFormula(5, 9, "=FORMULATEXT(D1:D3)", default, hasSaved: false, held: false, FormulaKind.Ordinary);
        k.Calc();
        k.Error("J6", ErrorCode.Unsupported);
    }

    static void Unchecked()
    {
        var b = new Book();
        // The Bessel functions follow Excel's approximations, which are good to six figures or a little more: beside R's values
        // they differ from the seventh on. Excel's documentation shows 0.329925829 for BESSELJ(1.9,2), as here; R has 0.329925728.
        // So they stay off the checked list, for viewing only.
        b.IsNear("=BESSELI(1.5,1)", 0.98166642857790765, 1e-6); b.IsNear("=BESSELJ(1.9,2)", 0.32992572769238726, 1e-6); b.IsNear("=BESSELK(1.5,1)", 0.2773878004568438, 1e-6);
        b.IsNear("=BESSELY(2.5,1)", 0.1459181379667859, 1e-6); b.IsNear("=BESSELJ(30,5)", -0.14324029551207709, 1e-6); b.IsNear("=BESSELI(0.1,0)", 1.0025015629340956, 1e-6);
        b.IsNear("=BESSELK(10,3)", 2.7252700256598695e-05, 1e-6); b.IsNear("=BESSELY(8.5,2)", -0.27636244169485508, 1e-6);
        foreach (var (formula, shown) in new[] { ("=BESSELJ(1.9,2)", 0.329925829), ("=BESSELI(1.5,1)", 0.981666428), ("=BESSELK(1.5,1)", 0.277387804), ("=BESSELY(2.5,1)", 0.145918138) })
        {
            Value v = b.Eval(formula);
            T.True(v.IsNumber && Math.Abs(v.Number - shown) <= 0.5000001e-9, $"{formula}: Excel's documentation shows {shown.ToString("R", CultureInfo.InvariantCulture)}, got {Book.Show(v)}");
        }
        b.F("A8", "=BESSELJ(1.9,2)");
        b.IsNumber("""=VALUE("12.5")""", 12.5); b.IsText("""=TEXT(1234.567,"#,##0.00")""", "1,234.57"); b.IsText("""=TEXT(0.256,"0.0%")""", "25.6%");
        b.IsText("""=TEXT(12345.678,"0.00E+00")""", "1.23E+04"); b.IsText("""=TEXT(5,"000")""", "005"); b.IsError("""=TEXT(5,"[Red]0")""", ErrorCode.Unsupported);
        b.IsText("=CHAR(65)", "A"); b.IsNumber("""=CODE("A")""", 65);
        // Text counted in bytes is counted in characters here, as Excel counts it where the language is not one of two-byte characters.
        b.IsNumber("""=LENB("abc")""", 3); b.IsText("""=LEFTB("abcdef",2)""", "ab"); b.IsText("""=RIGHTB("abcdef",2)""", "ef"); b.IsText("""=MIDB("abcdef",2,3)""", "bcd");
        b.IsNumber("""=FINDB("c","abc")""", 3); b.IsNumber("""=SEARCHB("C","abc")""", 3); b.IsText("""=REPLACEB("abcdef",2,3,"X")""", "aXef");
        b.IsText("""=ASC("abc")""", "abc"); b.IsText("""=DBCS("abc")""", "abc"); b.IsError("""=JIS("abc")""", ErrorCode.Name); b.IsError("=PHONETIC(B1)", ErrorCode.NA);
        b.F("A1", "=TODAY()").F("A2", "=NOW()").F("A3", "=RAND()").F("A4", "=RANDBETWEEN(3,5)").F("A5", """=LEN(TEXT(5,"0.0"))""").F("A6", "=SUM(RANDARRAY(2,2,3,5,TRUE))").F("A7", """=LENB("abc")""");
        b.Calc();
        T.True(b.V("A1").Number > 46000 && b.V("A2").Number >= b.V("A1").Number, "today's day number");
        T.True(b.V("A3").Number is >= 0 and < 1 && b.V("A4").Number is >= 3 and <= 5 && b.V("A6").Number is >= 12 and <= 20, "random numbers in their range");
        foreach (string cell in new[] { "A1", "A2", "A3", "A4", "A5", "A6", "A7", "A8" })
            T.True(!b.Usable(cell) && b.State(cell).Preview, $"{cell}: a function that is not on the checked list gives a viewing-only result");
        double first = b.V("A3").Number;
        T.Same(b.Calc(), 5, "the five formulas that change at every calculation are worked out again");
        T.True(b.V("A3").Number != first, "a new random number");
    }
}
