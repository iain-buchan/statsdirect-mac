using System.Collections.Concurrent;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// The rule by which the cells beside a formula are blanks to rely on or not (Shape in Doubts.cs), beyond the arrays that were
/// recorded (FootprintTests): every function that needs cells with every way to a list of values, edits in the doubtful cells, a
/// file read in either order, and the other side of it, the formulas that are certain to give one value.
/// </summary>
static class BesideTests
{
    public static void All()
    {
        T.Run("beside a formula: a function that needs cells and is given a list of values", ListWhereCellsBelong);
        T.Run("beside a formula: the same in a file, with names for IFERROR, and with edits in the doubtful cells", ListWhereCellsBelongInAFile);
        T.Run("beside a formula: the cells beyond what blocks an array whose saved result is #SPILL!", BeyondBlocker);
        T.Run("beside a formula: no array that Excel gave is one value by the rule", NeverOneValue);
    }

    static void RightOrNotForUse(Book b, string a1, Value right, string what)
    {
        Value v = b.V(a1);
        bool same = v.Kind == right.Kind && (v.IsText ? v.Text == right.Text : v.Number == right.Number);
        T.True(same || !b.Usable(a1), $"{what}: {a1} should be {Book.Show(right)} or not for use, and is {Book.Show(v)}, for use");
    }

    /// <summary>The functions that need cells, each with @ for an argument that may be a list.</summary>
    static readonly string[] NeedCells =
    [
        "SUMIF(@,\">0\")", "SUMIF(A1:A3,\">0\",@)", "SUMIFS(@,A1:A3,\">0\")", "SUMIFS(A1:A3,@,\">0\")", "COUNTIF(@,\">0\")", "COUNTIFS(@,\">0\")", "COUNTIFS(A1:A3,\">0\",@,\">0\")",
        "AVERAGEIF(@,\">0\")", "AVERAGEIFS(A1:A3,@,\">0\")", "MAXIFS(@,A1:A3,\">0\")", "MINIFS(A1:A3,@,\">0\")", "COUNTBLANK(@)", "SUBTOTAL(9,@)", "SUBTOTAL(9,A1:A3,@)",
        "RANK(1,@)", "RANK.EQ(1,@)", "RANK.AVG(1,@)", "AREAS(@)", "DSUM(@,1,E1:E2)", "DCOUNT(A1:B3,1,@)", "DCOUNTA(@,1,E1:E2)", "DGET(@,1,E1:E2)", "DMAX(@,1,E1:E2)", "DMIN(@,1,E1:E2)",
        "DPRODUCT(@,1,E1:E2)", "DAVERAGE(@,1,E1:E2)", "DSTDEV(@,1,E1:E2)", "DSTDEVP(@,1,E1:E2)", "DVAR(@,1,E1:E2)", "DVARP(@,1,E1:E2)",
    ];

    /// <summary>
    /// COUNTIF and its kin need cells. Of a list of values Excel makes an error for each of them in an array formula:
    /// =COUNTIF(INDEX({1,2},1,0),1) fills two cells. Here it is one error or is not calculated, so nothing may rely on the cells
    /// beside it (Windows Codex's check of 4390b17; Excel for Windows 16.0.20625).
    /// </summary>
    static void ListWhereCellsBelong()
    {
        static Book With(string formula, FormulaKind kind = FormulaKind.Dynamic)
        {
            var b = new Book();
            b.W.DefineName("Two", "={1,2}");
            b.W.DefineName("Fallback", "=IFERROR(1/0,Sheet1!$A$1:$B$3)");
            b.W.DefineName("Handed", "=LAMBDA(x,IFERROR(1/0,x))");
            b.Set("A1", 1).Set("A2", 2).Set("A3", 3).Set("B1", 4).Set("B2", 5).Set("B3", 6).Set("E1", 1).Set("E2", 2);
            b.S.SetFormula(0, 7, formula, kind);
            b.F("K1", "=SUM(H2:H9)").F("K2", "=COUNT(I1:J1)").F("K3", "=IF(H2=\"\",\"no data\",H2)");
            b.Calc();
            return b;
        }

        string[] lists =
        [
            "INDEX({1,2;3,4},1,0)", "INDEX({1,2;3,4},,2)", "INDEX(SEQUENCE(3),0)", "INDEX(IF(A1:A3>1,A1:A3),0)", "IF(TRUE,{1;2})", "IF({1,0},A1:A3,B1:B3)", "CHOOSE(1,{1,2})", "IFS(TRUE,{1,2})",
            "SWITCH(1,1,{1;2})", "XLOOKUP(1,{1,2},{10,20;30,40})", "Two", "INDEX(Two,0)", "Fallback", "INDEX(Fallback,1)", "INDEX(Fallback,0,1)", "LET(x,{1,2},IF(TRUE,x))", "LAMBDA(x,IF(TRUE,x))({1,2})",
        ];
        foreach (string list in lists)
            foreach (string function in (string[])[.. NeedCells, "ROW(@)", "COLUMN(@)", "CELL(\"row\",@)", "FORMULATEXT(@)", "ISFORMULA(@)", "OFFSET(@,0,0)"])
            {
                string formula = "=" + function.Replace("@", list, StringComparison.Ordinal);
                var b = With(formula);
                if (b.S.SpillAt(0, 7) != null) continue;        // worked out here after all: then the cells beside it are what they are
                T.True(!b.Usable("K1") && !b.Usable("K2") && !b.Usable("K3"), formula + " may fill more than its own cell: what reads the cells beside it is not for use");
            }

        // An argument left empty is an error, once for each value of a list in a place for one value.
        foreach (string formula in new[] { "=AGGREGATE(14,6,IF(TRUE,,5),{1,2,3})", "=AGGREGATE({14,15},6,IF(TRUE,,5),1)" })
            T.True(!With(formula).Usable("K2"), formula + " fills several cells");

        // The cell itself, and not the number in it, may be what a LAMBDA hands on with IFERROR: then these are 1.
        foreach (string formula in new[] { "=IFERROR(ROW(LAMBDA(x,IFERROR(1/0,x))(A1)),-1)", "=IFERROR(ROW(CHOOSE(1,Handed)(A1)),-1)", "=IFERROR(ROW(REDUCE(1,{1},LAMBDA(a,b,Handed(A1)))),-1)", "=IFERROR(SUMIF(A1:A3,1,Handed(A1)),-1)" })
            foreach (var kind in new[] { FormulaKind.Dynamic, FormulaKind.Ordinary })
                RightOrNotForUse(With(formula, kind), "H1", Value.Num(1), $"{formula}, {kind}");

        // Certain to be one value: what stands beside such a formula is left alone.
        foreach (string one in new[]
                 {
                     "=COUNTIF(INDEX({1,2},1,2),SUM(MYUDF(1)))", "=COUNTIF(IF(TRUE,A1:A3),SUM(MYUDF(1)))", "=COUNTIF(INDEX(A1:B3,0,1),SUM(MYUDF(1)))", "=ROWS(Two)*SUM(MYUDF(1))", "=ISREF(Two)*SUM(MYUDF(1))",
                     "=SHEETS(Two)*SUM(MYUDF(1))", "=SUBTOTAL(9,CHOOSE(1,A1:A3,B1:B3))+SUM(MYUDF(1))",
                 })
        {
            var b = With(one);
            T.True(!b.Usable("H1"), one + " is not worked out");
            T.True(b.V("K1").IsNumber && b.V("K2").IsNumber && b.Usable("K1") && b.Usable("K2"), one + " gives one value: the cells beside it are blanks like others");
        }
    }

    static void ListWhereCellsBelongInAFile()
    {
        // Excel for Windows gives -1 for each value (Windows Codex's check of 4390b17). A file's first value says nothing of the
        // others, so AH2 is for viewing only whatever the file holds, and the cells beside it are no blanks to rely on.
        foreach (string source in new[] { "GivenCol", "GivenRow", "INDEX(GivenCol,0)", "INDEX(GivenMatrix,1)", "INDEX(SEQUENCE(8),0)" })
        foreach (bool readersFirst in new[] { false, true })
        foreach (int saved in new[] { 0, 1, 2 })
        {
            var w = new Workbook { AgreementCountsAsChecked = true };
            var d = w.AddSheet("Data");
            var t = w.AddSheet("Trial");
            var p = w.AddSheet("Readers");
            w.DefineName("GivenCol", "IFERROR(1/0,Data!$B$1:$B$8)");
            w.DefineName("GivenRow", "IFNA(NA(),Data!$P$2:$W$2)");
            w.DefineName("GivenMatrix", "IFERROR(1/0,Data!$B$1:$C$6)");
            for (int i = 0; i < 8; i++)
            {
                d.SetNumber(i, 1, 10 * (i + 1));
                d.SetNumber(i, 2, i + 1);
                d.SetNumber(1, 15 + i, 10 * (i + 1));
            }
            bool across = source is "GivenRow" or "INDEX(GivenMatrix,1)";
            string formula = $"=IFERROR(COUNTIF({source},20),-1)";
            int r = across ? 1 : 2, c = across ? 34 : 33;
            void Readers()
            {
                p.SetFormula(0, 0, across ? "=IFERROR(N(Trial!AI2),-711)" : "=IFERROR(N(Trial!AH3),-711)");
                p.SetFormula(0, 1, "=SUM(A1,1)");
                p.SetFormula(0, 2, "=IFERROR(N(Trial!AG2),-712)");
            }
            if (saved > 0) w.BeginLoad();
            if (readersFirst) { Readers(); if (saved == 0) w.Recalculate(); }
            if (saved == 0) t.SetFormula(1, 33, formula);
            else t.LoadFormula(1, 33, formula, Value.Num(-1), saved == 2, false, FormulaKind.Dynamic);
            if (!readersFirst) Readers();
            if (saved > 0) w.EndLoad();
            void Check()
            {
                w.Recalculate();
                T.True(!t.IsUsable(1, 33) && !t.IsUsable(r, c), formula + " possible spill");
                T.True(!p.IsUsable(0, 0) && !p.IsUsable(0, 1), formula + " dependent readers");
                T.True(p.IsUsable(0, 2) && p.GetNumber(0, 2) == 0, "a genuine blank to the left");
            }
            Check();
            w.VerifySaved();
            Check();
            w.ReleaseHolds();
            Check();
            t.SetNumber(r, c, 17);
            w.Recalculate();
            T.True(t.IsUsable(r, c) && p.IsUsable(0, 0) && p.GetNumber(0, 0) == 17, "typed value");
            t.Clear(r, c);
            Check();
            t.Clear(1, 33);
            w.Recalculate();
            T.True(t.IsUsable(r, c) && p.IsUsable(0, 0) && p.GetNumber(0, 0) == 0, "blank after removing the formula");
            t.SetFormula(1, 33, formula, FormulaKind.Ordinary);
            w.Recalculate();
            T.True(t.IsUsable(r, c) && p.IsUsable(0, 0) && p.GetNumber(0, 0) == 0, "ordinary formula does not spill");
        }
    }

    /// <summary>
    /// A file gives #SPILL! as the result of an array formula. What stands in the way may stand anywhere in the range that it wants, so
    /// until the size is known the empty cells beyond it are no blanks to rely on (Windows Codex's check of 4390b17).
    /// </summary>
    static void BeyondBlocker()
    {
        foreach (bool agreement in new[] { false, true })
        foreach (bool reverse in new[] { false, true })
        foreach (var (formula, blocker, here, expected) in new[] {
            ("=SEQUENCE(6)", "H2", "H4", 4),
            ("=SEQUENCE(1,6)", "I1", "K1", 4),
            ("=SEQUENCE(6,6)", "I2", "K4", 22) })
        {
            var b = new Book();
            var other = b.W.AddSheet("Other");
            b.W.AgreementCountsAsChecked = agreement;
            b.W.BeginLoad();
            b.Set("C1", 1).Set(blocker, 7);
            if (!reverse) b.Saved("H1", formula, Value.Err(ErrorCode.Spill));
            b.Saved("Q1", $"={here}+C1", Value.Num(1));
            b.Saved("R1", "=IFERROR(Q1,999)", Value.Num(1));
            b.Saved("A1", "=IFERROR(Sheet1!R1,123)", Value.Num(1), sheet: other);
            b.Saved("G1", "=C1+2", Value.Num(3));
            if (reverse) b.Saved("H1", formula, Value.Err(ErrorCode.Spill));
            b.W.EndLoad();
            void Check()
            {
                b.Number("Q1", 2);
                b.Number("R1", 2);
                T.True(!b.Usable(here) && !b.Usable("Q1") && !b.Usable("R1") && !b.Usable("A1", other), formula);
                T.True(b.Usable(blocker) && b.Usable("G1") && b.V("G1").Number == 4, "independent values");
            }
            b.Set("C1", 2).Calc();
            Check();
            T.Same(b.W.VerifySaved().Count, 0, formula);
            Check();
            T.True(b.Usable("H8"), "a blank beyond the verified range");
            b.Clear(blocker).Calc();
            b.Number(here, expected);
            b.Number("R1", expected + 2);
            T.True(b.Usable("R1") && b.Usable("A1", other) && b.V("A1", other).Number == expected + 2, "recovered");
        }

        // On hold, or not worked out here, the formula keeps the file's #SPILL! after the check too, and with it the unknown size.
        foreach (var (formula, held) in new[] { ("=SEQUENCE(6)", true), ("=RANDARRAY(6)", true), ("=SEQUENCE(6)*MYUDF(1)", false) })
        {
            var b = new Book();
            b.W.BeginLoad();
            b.Set("C1", 1).Set("H2", 7);
            b.S.LoadFormula(0, 7, formula, Value.Err(ErrorCode.Spill), true, held, FormulaKind.Dynamic, 1, 1);
            b.Saved("Q1", "=COUNTBLANK(H4)", Value.Num(1)).Saved("Q2", "=COUNTBLANK(G4)", Value.Num(1));
            b.W.EndLoad();
            b.W.VerifySaved();
            b.Set("C1", 2).Calc();
            T.True(!b.Usable("H4") && !b.Usable("Q1"), formula + " may want the cells beyond the one in its way");
            T.True(b.Usable("H2") && b.Usable("G4") && b.Usable("Q2"), "what stands in the way, and a blank to the left");
            // Whatever is typed in the cells that it may want: on hold nothing says more about its size than before. A formula that is not
            // worked out here is asked again then, and reaches as far as any other of that kind: not past what stands in its way.
            b.F("Q3", "=H4+C1"); b.Calc();
            foreach (var (at, number) in new[] { ("J100", 1.0), ("H2", 8), ("C1", 3), ("H100", 5), ("H3", 6), ("C1", 4) })
            {
                b.Set(at, number).Calc();
                T.True(b.Usable("H5") != held && b.Usable("Q1") != held && b.Usable("Q3") != held && b.Usable("H4") != held, formula + " after " + at);
                T.True(b.Usable("H2") && b.Usable("G4") && b.Usable("Q2"), "what stands in the way, and a blank to the left, after " + at);
            }
            // Nor do rows and columns that are put in and taken out below it and beside it.
            foreach (var (what, change) in new (string, Func<string?>)[] {
                ("rows in", () => b.W.InsertRows(b.S, 50, 3)), ("rows out", () => b.W.DeleteRows(b.S, 60, 2)), ("a row in below it", () => b.W.InsertRows(b.S, 1, 1)),
                ("that row out", () => b.W.DeleteRows(b.S, 1, 1)), ("a column in to the right", () => b.W.InsertColumns(b.S, 12, 1)), ("that column out", () => b.W.DeleteColumns(b.S, 12, 1)) })
            {
                T.Same(change(), null, what);
                b.Calc();
                T.True(b.Usable("H5") != held && b.Usable("Q1") != held && b.Usable("Q3") != held || what is "a row in below it" or "a column in to the right", formula + " after " + what);
                T.True(!held || !b.Usable("H6"), "beyond what stands in the way, after " + what);
            }
            b.Clear("H2").Clear("H3").Clear("H100").Clear("J100").Calc();
            T.True(!b.Usable("H4") && !b.Usable("Q1") && !b.Usable("Q3"), formula + " when nothing is in its way any more");
        }
    }

    /// <summary>The rule itself: of no formula to which Excel gave an array does it say that it is certain to give one value, whether or not the formula is worked out here.</summary>
    static void NeverOneValue()
    {
        var wrong = new ConcurrentBag<string>();
        int asked = 0;
        foreach (string file in (string[])["excel-handed-on.txt", "excel-stored-as.txt", "excel-names.txt", "excel-names-contents.txt", "excel-names-everyday.txt", "excel-names-scopes.txt", "excel-index.txt", "excel-cells-of-lists.txt"])
            Parallel.ForEach(HandedOnTests.Read(Path.Combine(AppContext.BaseDirectory, file)), section =>
            {
                bool first = file == "excel-handed-on.txt";
                var (book, sheet) = HandedOnTests.Fresh(section);
                foreach (var parts in section.Cases)
                {
                    if (parts[0] == "-" || !(first ? parts[^1..] : parts[2..]).Any(there => there[0] == '{' && there.AsSpan().IndexOfAny(',', ';') > 0)) continue;
                    string formula = parts[first ? 0 : 1];
                    Interlocked.Increment(ref asked);
                    sheet.SetFormula(1, 33, "=" + formula, FormulaKind.Dynamic, 1, 1);
                    if (Shape.OneValue(book.Formulas.Definition(sheet.Columns[33]!.Formulas![1] - 1).Root)) wrong.Add(formula);
                    sheet.Clear(1, 33);
                }
            });
        T.Note($"{asked} formulas to which Excel gave an array");
        T.True(asked > 10000, $"only {asked} formulas were asked about");
        T.True(wrong.IsEmpty, $"{wrong.Count} count as one value: " + string.Join("; ", wrong.Order(StringComparer.Ordinal).Take(8)));
    }
}
