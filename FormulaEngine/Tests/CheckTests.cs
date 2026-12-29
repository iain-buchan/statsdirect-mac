using System.Globalization;

namespace StatsDirect.Formulas.Tests;

// The findings of the check of commits 39f75188, 117b2773 and 9b1c951c (28 and 29 December 2026), each as a case. The
// numbers in the names are the check's.
static class CheckTests
{
    public static void All()
    {
        T.Run("check 1: a function that answers for each range of a list, and the cells beside it", ListOfRanges);
        T.Run("check 2: ISFORMULA of several cells, and of a cell of an old array formula", IsFormulaOfSeveral);
        T.RunLong("check 3: what the arrays of a formula hold", WhatArraysHold);
        T.RunLong("check 4: every formula has its time, and stops when asked", EveryFormulaHasItsTime);
        T.Run("check 4: loops inside a function stop when asked", LongLoopsStop);
        T.Run("check 4: a whole worksheet takes as long as its cells", WholeWorksheet);
        T.Run("check 4: SEARCH with a wildcard reads a text once", SearchReadsOnce);
        T.Run("check 5: a list of random length is a list", ListOfRandomLength);
        T.RunLong("check 6: a pattern given up on one text, and the formulas beside it", PatternGivenUp);
        T.Run("check 7: a stop during the comparison with the file", StopDuringComparison);
        T.Run("check 8: a chain of lists too long to follow", ChainTooLong);
        T.Run("check 9: a name is read once for all its formulas", NameReadOnce);
        T.Run("check 9: names read once and names read each time", NamesOnceAndEachTime);
        T.Run("check 10: one value, however long the sum", LongSumIsOneValue);
    }

    static void NameReadOnce()
    {
        // Fifteen names, each made of the two before it: the last stands for 1,219 readings.
        var b = new Book();
        b.Set("A1", 1).Set("A2", 2);
        b.W.DefineName("N_1", "=Sheet1!$A$1"); b.W.DefineName("N_2", "=Sheet1!$A$2");
        var values = new double[16];
        values[1] = 1; values[2] = 2;
        for (int k = 3; k <= 15; k++) { b.W.DefineName("N_" + k, $"=N_{k - 1}+N_{k - 2}"); values[k] = values[k - 1] + values[k - 2]; }
        long before = GC.GetTotalMemory(true);
        for (int r = 0; r < 3000; r++) b.S.SetFormula(r + 5, 3, $"=N_{15 - r % 3}*{r + 1}");
        long taken = GC.GetTotalMemory(true) - before;
        T.Same(b.W.FormulaDefinitionCount, 3000, "formulas that differ");
        T.True(taken < 12_000_000, $"3,000 formulas hold {taken / 1000} kB");
        b.Calc();
        void Right(int down, double a1)
        {
            // N_k is so many times A1 and so many times A2.
            for (int r = 0; r < 3000; r++)
            {
                double expected = (values[15 - r % 3] + (a1 - 1) * (15 - r % 3 == 15 ? 233 : 15 - r % 3 == 14 ? 144 : 89)) * (r + 1);
                Value v = b.S.GetValue(r + 5 + down, 3);
                T.True(v.IsNumber && v.Number == expected && b.S.IsUsable(r + 5 + down, 3), $"row {r}: {Book.Show(v)}, expected {expected}");
            }
        }
        Right(0, 1);
        b.Set("A1", 5).Calc();
        Right(0, 5);
        b.W.InsertRows(b.S, 3, 1);
        b.Calc();
        Right(1, 5);
        long after = GC.GetTotalMemory(true) - before;
        T.True(after < 16_000_000, $"and with a row put in {after / 1000} kB");
        // A name that is defined again means the new thing to the formulas that come after.
        b.F("F1", "=N_1+100").W.DefineName("N_1", "=Sheet1!$A$2");
        b.F("F2", "=N_1+200").F("F3", "=N_3+300");
        b.Calc();
        b.Number("F1", 105, "read before the name changed"); b.Number("F2", 202, "read after it"); b.Number("F3", 304, "and through another name");
        // The last operation of a cell's formula makes 0 of a rounding step (Value.NearZero); that of a name does so where the name is all there is.
        b.W.DefineName("Step", "=0.1+0.2-0.3");
        b.F("G1", "=Step").F("G2", "=Step*1").F("G3", "=Step").F("G4", "=2*Step");
        b.Calc();
        b.Number("G1", 0); b.Number("G2", 0.1 + 0.2 - 0.3); b.Number("G3", 0); b.Number("G4", 2 * (0.1 + 0.2 - 0.3));

        // A name without dollar signs is a distance from the cell that uses it. It is not worked out here; the file's
        // result goes as soon as the cell it was made from changes, and not when another does.
        var c = new Book();
        c.W.DefineName("BelowRight", "=Sheet1!B2"); c.W.DefineName("AboveLeft", "=Sheet1!XFD1048576");
        c.W.BeginLoad();
        c.Set("B2", 1).Set("E11", 7).Set("E12", 8).Set("C9", 5);
        c.Saved("D10", "=BelowRight", Value.Num(7)).Saved("D11", "=BelowRight", Value.Num(8)).Saved("D12", "=AboveLeft", Value.Num(3)).Saved("H1", "=AboveLeft+1", Value.Num(3)).Saved("D9", "=1+AboveLeft", Value.Num(9));
        c.Set("C8", 8);
        c.W.EndLoad();
        c.Calc();
        c.Number("D10", 7); T.True(!c.Usable("D10"), "the file's result is no result to use");
        c.Set("B2", 2).Calc();
        c.Number("D10", 7, "a change in the cell the name's text shows"); c.Number("D11", 8);
        c.Set("E11", 70).Set("C8", 9).Calc();
        c.Error("D10", ErrorCode.Unsupported, "a change in the cell the name means there"); c.Number("D11", 8, "the next row reads another cell");
        c.Error("D9", ErrorCode.Unsupported, "the cell above to the left"); c.Number("D12", 3);
    }

    static void NamesOnceAndEachTime()
    {
        // Names of every kind, made of one another at random (rings, functions that call themselves, names of a worksheet,
        // names that are not read), and formulas with them: what is read once and shared must be what is read each time.
        var random = new Random(2912);
        string[] kinds =
        [
            "Sheet1!$A$1", "Sheet1!$A$1:$A$3", "$B$2", "$B$1:$B$3", "B2", "{0}+{1}", "{0}-{1}", "({0}-{1})", "SUM({0},{1})", "LAMBDA(n,IF(n<=0,1,{0}(n-1)))", "LAMBDA(n,n+{0})",
            "LET(a,{0},a+a)", "NOSUCH({0})", "Gone!$A$1", "INDIRECT(\"Sheet1!A1\")", "ROW()", "SUBTOTAL(9,{0})", "IMSUM(\"1+i\",{0})", "3", "\"text\"", "South!{0}", "IF({0}", "COUNTIF({0},\">1\")",
            "Sheet1!$C$1#", "ROWS({0})", "INDEX({0},1)", "@{0}", "OFFSET({0},0,0)", "IFERROR({0},{1})", "{0}(2)", "MAP({0},LAMBDA(x,x*2))", "_xlfn.STDEV.S({0},{1})", "COUNT({0},{0},{0})", "{0}*{0}",
        ];
        string[] uses =
        [
            "={0}", "={0}+{1}", "={0}-{1}", "=({0})", "={0}*2", "=ROWS({0})", "=SUM({0},{1})", "={0}(3)", "=@{0}", "=South!{0}", "=COUNT({0},{1})", "=LET(q,{0},q+{1})", "=INDEX({0},1)", "=IFERROR({0},-1)", "=-{0}",
        ];
        int formulas = 0, usable = 0, declined = 0;
        for (int round = 0; round < 300; round++)
        {
            Workbook[] books = [new() { StructureAdopts = true }, new() { StructureAdopts = false }];
            int count = 3 + random.Next(9);
            string Name() => "N_" + random.Next(count);
            var defined = new List<(string Name, string Text, bool Own)>();
            for (int k = 0; k < count; k++) defined.Add(("N_" + k, string.Format(kinds[random.Next(kinds.Length)], Name(), Name()), false));
            // Chains deeper than names are followed, and sums that double at each step.
            if (round % 10 == 0) for (int k = 1; k < 40; k++) defined.Add(("N_" + (count + k), "N_" + (k == 1 ? 0 : count + k - 1) + "+1", false));
            if (round % 10 == 1) for (int k = 1; k < 12; k++) defined.Add(("N_" + (count + k), string.Format("N_{0}+N_{0}", k == 1 ? 0 : count + k - 1), false));
            int all = defined.Count(d => !d.Own) + (round % 10 < 2 ? 1 : 0);
            if (round % 3 == 0) for (int k = 0; k < 3; k++) defined.Add((Name(), string.Format(kinds[random.Next(kinds.Length)], Name(), Name()), true));
            var written = new List<(int Sheet, int Row, string Text, FormulaKind Kind)>();
            for (int r = 0; r < 40; r++)
            {
                string Any() => round % 10 < 2 && random.Next(3) == 0 ? "N_" + random.Next(all) : Name();
                written.Add((random.Next(2), r + 10, string.Format(uses[random.Next(uses.Length)], Any(), Any()), random.Next(3) == 0 ? FormulaKind.Ordinary : FormulaKind.Dynamic));
            }
            foreach (var w in books)
            {
                w.MostNamesInFormula = 200;
                var one = w.AddSheet("Sheet1");
                var south = w.AddSheet("South");
                foreach (var s in new[] { one, south })
                    for (int r = 0; r < 3; r++) { s.SetNumber(r, 0, r + 1.5); s.SetNumber(r, 1, 10 * r + (s == one ? 1 : 2)); }
                one.SetFormula(0, 2, "=SEQUENCE(3)");
                foreach (var (name, text, own) in defined) w.DefineName(name, text, own ? south : null);
                foreach (var (sheet, row, text, kind) in written) (sheet == 0 ? one : south).SetFormula(row, 3, text, kind);
                w.Recalculate();
            }
            Same("read");
            foreach (var w in books) { T.Same(w.InsertRows(w.Sheets[0], 0, 1), null, "a row put in"); w.Recalculate(); }
            Same("a row put in");
            foreach (var w in books) { T.Same(w.RenameSheet(w.Sheets[1], "North"), null, "a worksheet renamed"); T.Same(w.InsertSheet(2, "Gone", out _), null, "a worksheet put in"); w.Recalculate(); }
            Same("a worksheet renamed and one put in");

            void Same(string when)
            {
                string What() => $"round {round}, {when}; names " + string.Join("; ", defined.Select(d => (d.Own ? "South!" : "") + d.Name + "=" + d.Text));
                T.True(books[0].NotCalculated.SetEquals(books[1].NotCalculated), What() + ": the reasons, " + string.Join(", ", books[0].NotCalculated) + " and " + string.Join(", ", books[1].NotCalculated));
                foreach (var (sheet, row, text, kind) in written)
                {
                    int at = sheet == 0 && when != "read" ? row + 1 : row;
                    Sheet x = books[0].Sheets[sheet], y = books[1].Sheets[sheet];
                    FormulaDefinition d = Definition(x, at, 3), e = Definition(y, at, 3);
                    string here = $"{x.Name} row {at + 1} {text} ({kind}), {What()}";
                    T.True(d.Refs.Length == e.Refs.Length && d.Waits.SequenceEqual(e.Waits), here + ": as many references, and the same to wait for");
                    for (int i = 0; i < d.Refs.Length; i++)
                    {
                        RefTemplate p = d.Refs[i], q = e.Refs[i];
                        T.True(p.OnSheet?.Name == q.OnSheet?.Name && p.Row0 == q.Row0 && p.Col0 == q.Col0 && p.Row1 == q.Row1 && p.Col1 == q.Col1, here + ": reference " + i);
                    }
                    T.True(d.Volatile == e.Volatile && d.AtRunTime == e.AtRunTime && d.ComplexText == e.ComplexText && d.UsesNames == e.UsesNames && d.AsksWhere == e.AsksWhere && d.Subtotals == e.Subtotals &&
                           d.NamesMissingSheet == e.NamesMissingSheet && d.ReadsByPlace == e.ReadsByPlace, here + ": what is noted of the formula");
                    Value v = x.GetValue(at, 3), u = y.GetValue(at, 3);
                    T.True(v.Kind == u.Kind && (v.Kind == ValueKind.Text ? v.Text == u.Text : v.Number == u.Number) && x.IsUsable(at, 3) == y.IsUsable(at, 3), here + $": {Book.Show(v)} and {Book.Show(u)}");
                    formulas++;
                    if (x.IsUsable(at, 3)) usable++;
                    if (v.IsError && v.Error == ErrorCode.Unsupported) declined++;
                }
            }
        }
        T.True(usable > 1000 && declined > 1000, "both kinds are there");
        T.Note($"{formulas} formulas with names, {usable} of them for use, {declined} not calculated");
    }

    static FormulaDefinition Definition(Sheet sheet, int row, int col) => sheet.Workbook.Formulas.Definition(sheet.ColOrNull(col)!.Formulas![row] - 1);

    static void WhatArraysHold()
    {
        // Every way to more memory than a formula may take, with 20 megabytes allowed. The first three are the check's.
        string[] tooMuch =
        [
            "=REPT(\"x\",32000)&SEQUENCE(100000)", "=SUM(LEN(SUBSTITUTE(REPT(\"x\",3000),\"x\",REPT(\"y\",10))&SEQUENCE(200000)))",
            "=ROWS(REDUCE(\"\",SEQUENCE(100000),LAMBDA(a,i,VSTACK(a,REPT(\"x\",32000)))))",
            "=ROWS(MAP(SEQUENCE(100000),LAMBDA(i,REPT(\"x\",32000))))", "=ROWS(MAP(SEQUENCE(100000),LAMBDA(i,CONCAT(A1:A9,REPT(\"x\",30000)))))",
            "=ROWS(MAKEARRAY(1000,1000,LAMBDA(r,c,REPT(\"x\",r+c+9000))))", "=ROWS(SCAN(\"\",SEQUENCE(100000),LAMBDA(a,i,REPT(\"x\",32000))))",
            "=ROWS(BYROW(SEQUENCE(100000),LAMBDA(i,REPT(\"x\",32000))))", "=COLUMNS(BYCOL(SEQUENCE(1,10000),LAMBDA(i,REPT(\"x\",32000))))",
            "=ROWS(REPT(\"x\",SEQUENCE(100000,1,10000,0)))", "=ROWS(UPPER(REPT(\"x\",20000)&SEQUENCE(1000)))", "=ROWS(TEXT(SEQUENCE(1000,1000),\"0.000000\"))",
            "=LET(a,REPT(\"x\",9000)&SEQUENCE(500),b,REPT(\"y\",9000)&SEQUENCE(500),c,REPT(\"z\",9000)&SEQUENCE(500),SUM(LEN(a))+SUM(LEN(b))+SUM(LEN(c))+ROWS(a))",
            "=LAMBDA(a,b,c,ROWS(a)+ROWS(b)+ROWS(c))(REPT(\"x\",9000)&SEQUENCE(500),REPT(\"y\",9000)&SEQUENCE(500),REPT(\"z\",9000)&SEQUENCE(500))",
            "=ROWS(VSTACK(LET(a,REPT(\"x\",9000)&SEQUENCE(500),a),LET(a,REPT(\"y\",9000)&SEQUENCE(500),a),LET(a,REPT(\"z\",9000)&SEQUENCE(500),a)))",
            "=ROWS(GROUPBY(SEQUENCE(20000),SEQUENCE(20000),LAMBDA(x,REPT(\"x\",9000))))", "=SUM(SEQUENCE(1000,1000)*(SEQUENCE(1000,1000)+(SEQUENCE(1000,1000)-SEQUENCE(1000,1000))))",
        ];
        foreach (string f in tooMuch)
        {
            var b = new Book();
            b.W.FormulaMemoryLimit = 20_000_000;
            b.Set("A1", 2).F("J1", f).F("K1", "=A1*3");
            long before = GC.GetAllocatedBytesForCurrentThread();
            b.Calc();
            long taken = GC.GetAllocatedBytesForCurrentThread() - before;
            b.Error("J1", ErrorCode.Unsupported, f); T.True(!b.Usable("J1"), f + " is no result to use");
            T.True(b.W.NotCalculated.Contains(Holding.TooMuch), f + ": the workbook says why: " + string.Join("; ", b.W.NotCalculated));
            b.Number("K1", 6, "the formula beside it");
            if (!f.Contains("REDUCE") && !f.Contains("SCAN")) T.True(taken < 120_000_000, $"{f}: given up after {taken / 1_000_000} MB");
        }
        // What is let go on the way does not count, however much it is in all: each of these holds a few megabytes at a time.
        foreach (var (f, expected) in new (string, double)[]
                 {
                     ("=" + string.Join("+", Enumerable.Repeat("SUM(SEQUENCE(1000,1000))", 60)), 60 * 500000500000.0), ("=SUM(MAP(SEQUENCE(200),LAMBDA(i,SUM(SEQUENCE(1000,1000)))))", 200 * 500000500000.0),
                     ("=REDUCE(0,SEQUENCE(200),LAMBDA(a,i,a+SUM(SEQUENCE(1000,1000))))", 200 * 500000500000.0), ("=SUM(SCAN(0,SEQUENCE(100),LAMBDA(a,i,SUM(SEQUENCE(1000,1000)))))", 100 * 500000500000.0),
                     ("=ROWS(REDUCE(0,SEQUENCE(200),LAMBDA(a,i,SEQUENCE(1000,1000))))", 1000), ("=SUM(MAP(SEQUENCE(2000),LAMBDA(i,LEN(REPT(\"x\",32000)))))", 64000000),
                     ("=REDUCE(0,SEQUENCE(100),LAMBDA(a,i,LET(x,SEQUENCE(1000,1000),y,x,a+SUM(y))))", 100 * 500000500000.0), ("=SUM(REDUCE(SEQUENCE(1000,1000),SEQUENCE(50),LAMBDA(a,i,a+1)))", 500000500000.0 + 50e6),
                     ("=SUM(1*(1*(1*(1*(1*(1*(1*(1*(1*(1*SEQUENCE(1000,1000)))))))))))", 500000500000.0), ("=SUM(LEN(SUBSTITUTE(REPT(\"ab\",1000)&SEQUENCE(1000),\"a\",\"c\")))", 2000 * 1000 + 2893),
                     ("=SUM(BYROW(SEQUENCE(1000,1000),LAMBDA(r,SUM(r))))", 500000500000.0), ("=ROWS(LET(a,SEQUENCE(1000,1000),a))", 1000),
                     ("=SUM(GROUPBY(MOD(SEQUENCE(20000),50),SEQUENCE(20000),LAMBDA(x,SUM(x)),0,0))", 200010000 + 1225),
                 })
        {
            var b = new Book();
            b.W.FormulaMemoryLimit = 40_000_000;
            b.IsNumber(f, expected);
            T.True(b.W.NotCalculated.Count == 0, f + ": nothing given up");
        }
        // Texts that stand in cells are held already: sorted, filtered and put together they are not taken twice.
        var c = new Book();
        c.W.FormulaMemoryLimit = 20_000_000;
        for (int r = 0; r < 3000; r++) c.S.SetText(r, 0, (r * 7919 % 3000).ToString("0000", CultureInfo.InvariantCulture) + new string('t', 9000));
        c.F("C1", "=ROWS(UNIQUE(SORT(A1:A3000)))").F("C2", "=ROWS(FILTER(A1:A3000,LEFT(A1:A3000,1)=\"1\"))").F("C3", "=LEFT(INDEX(SORT(VSTACK(A1:A3000,A1:A3000)),3),4)").F("C4", "=ROWS(IF(A1:A3000=\"\",\"\",A1:A3000))");
        c.F("C5", "=ROWS(IFERROR(A1:A3000,\"\"))").F("C6", "=SUM(LEN(TAKE(A1:A3000,5)))").F("C7", "=ROWS(MAP(A1:A500,LAMBDA(x,x)))");
        c.Calc();
        c.Number("C1", 3000); c.Number("C2", 1000); c.Text("C3", "0001"); c.Number("C4", 3000); c.Number("C5", 3000); c.Number("C6", 5 * 9004); c.Number("C7", 500);
        // With no limit of the workbook's own, and with the one it has.
        c.W.FormulaMemoryLimit = 0;
        c.IsNumber("=ROWS(REPT(\"x\",9000)&SEQUENCE(2000))", 2000);
        var full = new Book();
        full.F("A1", tooMuch[0]).F("B1", "=SUM(LEN(REPT(\"x\",1000)&SEQUENCE(100000)))");
        long start = GC.GetAllocatedBytesForCurrentThread();
        full.Calc();
        long all = GC.GetAllocatedBytesForCurrentThread() - start;
        full.Error("A1", ErrorCode.Unsupported, "a hundred thousand texts of 32,000 characters"); full.Number("B1", 100000 * 1000.0 + 488895, "a hundred thousand of a thousand");
        T.True(all < 1_500_000_000, $"{all / 1_000_000} MB were taken in all");
    }

    static void ChainTooLong()
    {
        // Lists side by side, each as long as a count of the next one makes it: every one changes the one before it, and
        // where the calculation is given up is set low here.
        Book Chain(int lists, int each)
        {
            var b = new Book();
            b.W.Calc.StoresForEach = each;
            for (int c = 0; c < lists; c++) b.S.SetFormula(0, c + 3, $"=SEQUENCE(COUNT(INDIRECT(\"{Tokenizer.ColumnLetters(c + 4)}2:{Tokenizer.ColumnLetters(c + 4)}9\"))+1)");
            for (int r = 1; r < 4; r++) b.S.SetNumber(r, lists + 3, r);
            b.Set("A1", 2).F("B1", "=A1*3");
            return b;
        }
        var whole = Chain(60, 1000);
        whole.Calc();
        T.True(whole.W.NotCalculated.Count == 0, "sixty lists are worked out: " + string.Join("; ", whole.W.NotCalculated));
        for (int c = 0; c < 60; c++) T.True(whole.S.GetValue(3, c + 3).IsNumber && whole.S.GetValue(4, c + 3).IsEmpty, $"list {c + 1} holds four values");
        var cut = Chain(60, 1);
        cut.Calc();
        T.True(cut.W.NotCalculated.Contains("array formulas that change what one another read without end"), "given up, and the workbook says why: " + string.Join("; ", cut.W.NotCalculated));
        cut.Number("B1", 6); T.True(cut.Usable("B1"), "a formula that has nothing to do with it");
        // What counts as a result is the result of the whole.
        int counted = 0;
        for (int c = 0; c < 60; c++)
            for (int r = 0; r < 12; r++)
            {
                if (!cut.S.IsUsable(r, c + 3)) continue;
                counted++;
                Value v = cut.S.GetValue(r, c + 3), right = whole.S.GetValue(r, c + 3);
                T.True(v.Kind == right.Kind && v.Number == right.Number, $"row {r + 1}, list {c + 1}: {Book.Show(v)} is given for use, and the whole gives {Book.Show(right)}");
            }
        T.Note($"{counted} cells of 720 for use after the calculation was given up");
        // The workbook goes on: with room to finish, everything is worked out.
        cut.W.Calc.StoresForEach = 1000;
        cut.W.RecalculateAll();
        for (int c = 0; c < 60; c++) for (int r = 0; r < 12; r++) T.True(Equals(cut.S.GetValue(r, c + 3), whole.S.GetValue(r, c + 3)) && cut.S.IsUsable(r, c + 3) == whole.S.IsUsable(r, c + 3), $"row {r + 1}, list {c + 1}, worked out afterwards");
    }

    /// <summary>Runs the calculation while another thread asks it to stop, again and again from the given time on. True when it stopped.</summary>
    static bool StoppedAfter(Workbook book, int milliseconds, Action calculate)
    {
        bool over = false, stopped = false;
        var stopper = new Thread(() =>
        {
            Thread.Sleep(milliseconds);
            while (!Volatile.Read(ref over)) { book.Stop(); Thread.Sleep(20); }
        });
        stopper.Start();
        try { calculate(); }
        catch (CalculationStopped) { stopped = true; }
        Volatile.Write(ref over, true);
        stopper.Join();
        return stopped;
    }

    const string Endless = "SUM(MAKEARRAY(1000,1000,LAMBDA(r,c,SUM(SEQUENCE(1000,1000)))))";

    static void EveryFormulaHasItsTime()
    {
        string[] slow =
        [
            "=SUM(BESSELJ(SEQUENCE(1000,100),SEQUENCE(1000)*40))", "=SUM(--ISNUMBER(SEARCH(SEQUENCE(1000,100),REPT(\"a,\",16000))))",
            "=SUM(F.INV.RT(0.05,3,SEQUENCE(1000,200)))", "=SUM(T.INV.2T(0.05,SEQUENCE(1000,200)))",
        ];
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (string f in slow)
        {
            var b = new Book();
            b.W.FormulaTimeLimit = 100;
            b.Set("A1", 2).F("B1", f).F("B2", "=A1*3");
            clock.Restart();
            b.Calc();
            T.True(clock.Elapsed.TotalSeconds < 1.5 * T.Slower, $"{f}: given up in good time ({clock.Elapsed.TotalSeconds:0.0} s)");
            b.Error("B1", ErrorCode.Unsupported, f); b.Number("B2", 6, "the formula beside it");
            T.True(b.W.NotCalculated.Contains(EvalContext.TooLong), "the workbook says why");

            b = new Book();
            b.W.FormulaTimeLimit = 0;
            b.Set("A1", 2).F("B1", f).F("B2", "=A1*3");
            clock.Restart();
            bool stopped = StoppedAfter(b.W, 100, () => b.Calc());
            T.True(stopped && clock.Elapsed.TotalSeconds < 1.5 * T.Slower, $"{f}: stops when asked ({clock.Elapsed.TotalSeconds:0.0} s)");
        }
        // Forty formulas that run into the limit do not take forty times the limit, and a formula after them is worked out.
        var many = new Book();
        many.W.FormulaTimeLimit = 200;
        for (int i = 1; i <= 40; i++) many.F("A" + i, "=" + Endless + "+" + i);
        many.F("B1", "=SUM(MAKEARRAY(20,20,LAMBDA(r,c,r*c)))").F("B2", "=SUM(A1:A40)");
        clock.Restart();
        many.Calc();
        T.True(clock.Elapsed.TotalSeconds < 2 * T.Slower, $"forty formulas without an end in sight ({clock.Elapsed.TotalSeconds:0.0} s)");
        many.Number("B1", 44100); T.True(many.Usable("B1"), "a formula after them is worked out");
        T.True(!many.Usable("A1") && !many.Usable("A40") && !many.Usable("B2"), "none of them is a result to use");
    }

    /// <summary>
    /// One formula for each kind of loop that went on, some without an end in sight, when every function had been given
    /// very large ranges, very long texts and very large numbers and was then asked to stop (16,298 formulas).
    /// </summary>
    static void LongLoopsStop()
    {
        const int rows = 300_000;
        var b = new Book();
        b.W.FormulaTimeLimit = 0;
        for (int i = 0; i < rows; i++)
        {
            b.S.SetNumber(i, 0, 1 + i * 7919L % 1000003 / 10.0);
            b.S.SetNumber(i, 1, 1 + i * 104729L % 1000003 / 10.0);
            b.S.SetText(i, 2, "t" + (i * 7919L % 1000003).ToString(CultureInfo.InvariantCulture));
        }
        for (int i = 0; i < 15_000; i++)
            for (int c = 3; c < 20; c++) b.S.SetNumber(i, c, 1 + (i * 31L + c * 7) % 1009 / 3.0);
        var results = b.W.AddSheet("Results");
        b.Calc();
        string[] slow =
        [
            "=DSUM(Sheet1!A1:T15000,3,Sheet1!A1:T15000)", "=DCOUNTA(Sheet1!C1:C300000,,Sheet1!C1:C300000)",
            "=INDEX(SORT(Sheet1!C1:C300000,1,-1),1)", "=INDEX(SORTBY(Sheet1!A1:A300000,Sheet1!C1:C300000,1,Sheet1!B1:B300000,-1),1)",
            "=ROWS(GROUPBY(Sheet1!C1:C300000,Sheet1!A1:A300000,SUM))", "=ROWS(UNIQUE(Sheet1!A1:C300000))",
            "=SUM(MMULT(SEQUENCE(1000,1000),SEQUENCE(1000,1000)))",
            "=ROWS(FILTERXML(\"<a>\"&REPT(\"<b/>\",7000)&\"</a>\",\"//b[count(//b)>3]\"))",
            "=TEXTBEFORE(REPT(\"a-b,\",8000),Sheet1!C1:C300000,-1)", "=ROWS(TEXTSPLIT(REPT(\"a-b,\",8000),Sheet1!C1:C300000))",
            "=SUM(COUNTIFS(Sheet1!A1:A300000,\"<\"&Sheet1!A1:A300000,Sheet1!B1:B300000,\">\"&Sheet1!B1:B300000))",
            "=COUNT(XMATCH(Sheet1!C1:C300000&\"x*\",Sheet1!C1:C300000,2))",
        ];
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int k = 0; k < slow.Length; k++)
        {
            // What is kept of the ranges, their numbers in order and the like, is built afresh for each formula.
            b.S.SetNumber(5, 0, k + 3); b.S.SetText(5, 2, "u" + k); b.S.SetNumber(5, 5, k + 3);
            results.SetFormula(0, 0, slow[k]);
            clock.Restart();
            bool stopped = StoppedAfter(b.W, 40, () => b.Calc());
            double took = clock.Elapsed.TotalSeconds;
            // (On a busy computer the shortest of them may be done before it is asked.)
            T.True(stopped || took < 0.5 * T.Slower, $"{slow[k]}: done in {took:0.00} s, and not stopped");
            T.True(took < 1 * T.Slower, $"{slow[k]}: stops when asked ({took:0.0} s)");
            results.SetNumber(0, 0, 0);
            b.Calc();
        }
    }

    static void WholeWorksheet()
    {
        // Columns of very different lengths: read as one block, some of them have ended long before the others.
        var random = new Random(20261229);
        var b = new Book();
        int[] lengths = [3, 5000, 40, 0, 1500, 1, 70, 700, 0, 12];
        const int rows = 5000;
        const double all = 1048576.0 * 16384;
        var cells = new Value[rows, lengths.Length];
        for (int c = 0; c < lengths.Length; c++)
            for (int r = 0; r < lengths[c]; r++)
                if (random.Next(4) > 0)
                    b.S.SetValue(r, c, cells[r, c] = random.Next(6) switch
                    {
                        0 => Value.Str("x"), 1 => Value.Bool(true),
                        _ => Value.Num((random.NextDouble() - 0.5) * Math.Pow(10, random.Next(-3, 12))),
                    });
        double sum = 0, positive = 0, largest = double.MinValue;
        int numbers = 0, texts = 0, filled = 0, above = 0;
        var list = new List<double>();
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < lengths.Length; c++)
            {
                Value v = cells[r, c];
                if (!v.IsEmpty) filled++;
                if (v.IsText) texts++;
                if (!v.IsNumber) continue;
                numbers++; sum += v.Number; list.Add(v.Number);
                largest = Math.Max(largest, v.Number);
                if (v.Number > 0) above++;
            }
        for (int c = 0; c < lengths.Length; c++)
            for (int r = 0; r < rows; r++)
                if (cells[r, c].IsNumber && cells[r, c].Number > 0) positive += cells[r, c].Number;
        list.Sort();
        double median = (list[(numbers - 1) / 2] + list[numbers / 2]) / 2;
        // Two blocks side by side, one a column further on: what is right of a positive number, and right of an empty cell.
        int emptyBeside = 0;
        double besideEmpty = 0;
        for (int c = 0; c + 1 < lengths.Length; c++)
            for (int r = 0; r < rows; r++)
            {
                if (cells[r, c].IsNumber && cells[r, c].Number > 0 && cells[r, c + 1].IsEmpty) emptyBeside++;
                if (cells[r, c].IsEmpty && cells[r, c + 1].IsNumber) besideEmpty += cells[r, c + 1].Number;
            }
        var results = b.W.AddSheet("Results");
        (string Formula, double Expected)[] cases =
        [
            ("=SUM(Sheet1!1:1048576)", sum), ("=SUBTOTAL(9,Sheet1!1:1048576)", sum), ("=AGGREGATE(9,4,Sheet1!A1:J5000)", sum),
            ("=COUNT(Sheet1!1:1048576)", numbers), ("=COUNTA(Sheet1!1:1048576)", filled), ("=SUBTOTAL(3,Sheet1!1:1048576)", filled),
            ("=MAX(Sheet1!1:1048576)", largest), ("=MEDIAN(Sheet1!1:1048576)", median), ("=COUNTBLANK(Sheet1!1:1048576)", all - filled),
            ("=COUNTIFS(Sheet1!1:1048576,\"x\")", texts), ("=COUNTIFS(Sheet1!1:1048576,\"\")", all - filled), ("=COUNTIFS(Sheet1!1:1048576,\"<>x\")", all - texts),
            ("=COUNTIFS(Sheet1!1:1048576,\"<>x\",Sheet1!1:1048576,\">0\")", above), ("=COUNTIFS(Sheet1!1:1048576,\">0\",Sheet1!1:1048576,\"\")", 0),
            ("=SUMIFS(Sheet1!1:1048576,Sheet1!1:1048576,\">0\",Sheet1!1:1048576,\"<>x\")", positive), ("=MAXIFS(Sheet1!1:1048576,Sheet1!1:1048576,\"<>x\")", largest),
            ("=COUNTIFS(Sheet1!A1:I5000,\">0\",Sheet1!B1:J5000,\"\")", emptyBeside), ("=COUNTIFS(Sheet1!B1:J1048576,\"\",Sheet1!A1:I1048576,\">0\")", emptyBeside),
            ("=SUMIFS(Sheet1!B1:J5000,Sheet1!A1:I5000,\"\")", besideEmpty), ("=SUMIFS(Sheet1!B:J,Sheet1!A:I,\"\")", besideEmpty),
        ];
        for (int k = 0; k < cases.Length; k++) results.SetFormula(k, 0, cases[k].Formula);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        b.Calc();
        T.True(clock.Elapsed.TotalSeconds < 1 * T.Slower, $"formulas over a whole worksheet ({clock.Elapsed.TotalSeconds:0.0} s)");
        for (int k = 0; k < cases.Length; k++)
        {
            Value v = results.GetValue(k, 0);
            T.True(v.IsNumber && v.Number == cases[k].Expected && results.IsUsable(k, 0), $"{cases[k].Formula}: {Book.Show(v)}, expected {cases[k].Expected:R}");
        }

        // A cell for viewing only below the end of a shorter column counts by the row it is in, however far the columns
        // reach: not where another test for one value fails, whichever of the two is written first.
        foreach (bool longer in (bool[])[false, true])
        {
            var c = new Book();
            c.Set("A1", "x").Set("B1", 1).F("B4000", "=BESSELJ(1,0)");
            if (longer) c.Set("A5000", 1);
            c.F("D1", "=COUNTIFS(A1:A5000,\"x\",B1:B5000,\">0\")").F("D2", "=COUNTIFS(B1:B5000,\">0\",A1:A5000,\"x\")");
            c.F("D3", "=COUNTIFS(B1:B5000,\"<>x\",A1:A5000,\"x\")").F("D4", "=COUNTIFS(B1:B5000,\"<>y\")").F("D5", "=COUNTIFS(B1:B5000,\"<>x\",A1:A5000,\"<>y\")").Calc();
            T.True(!c.Usable("B4000"), "a cell for viewing only");
            foreach (string at in (string[])["D1", "D2", "D3"]) { c.Number(at, 1); T.True(c.Usable(at), $"{at}: the row it is in fails the test for x (longer: {longer})"); }
            c.Number("D4", 5000); T.True(!c.Usable("D4"), $"every cell passes (longer: {longer})");
            c.Number("D5", 5000); T.True(!c.Usable("D5"), $"every cell passes both (longer: {longer})");
        }
    }

    static void SearchReadsOnce()
    {
        var b = new Book();
        string text = new('a', 4000);
        for (int r = 0; r < 2000; r++) { b.S.SetText(r, 0, text); b.S.SetFormula(r, 1, "=ISNUMBER(SEARCH(\"*x\",A" + (r + 1) + "))"); }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        b.Calc();
        T.True(clock.Elapsed.TotalSeconds < 2 * T.Slower, $"2,000 searches of 4,000 characters ({clock.Elapsed.TotalSeconds:0.0} s)");
        b.Logical("B1", false); b.Logical("B2000", false);
        // Against the plain way: the pattern tried from each place in turn. A last ~ with nothing after it counts for nothing.
        var random = new Random(20261229);
        var c = new Book();
        const int n = 4000;
        var expected = new int[n];
        for (int r = 0; r < n; r++)
        {
            string find = Drawn(random, "aab*?~", 1, 6), within = Drawn(random, "aaab*?~", 1, 12);
            int start = random.Next(1, within.Length + 1), end = 0;
            while (end < find.Length) end += find[end] == '~' ? 2 : 1;
            string pattern = end > find.Length ? find[..^1] : find;
            expected[r] = 0;
            for (int i = start - 1; i <= within.Length && expected[r] == 0; i++)
                if (Fits(pattern + "*", within[i..])) expected[r] = i + 1;
            c.S.SetText(r, 0, find); c.S.SetText(r, 1, within); c.S.SetNumber(r, 2, start);
            c.S.SetFormula(r, 3, $"=IFERROR(SEARCH(A{r + 1},B{r + 1},C{r + 1}),0)");
        }
        c.Calc();
        for (int r = 0; r < n; r++) c.Number("D" + (r + 1), expected[r], $"SEARCH(\"{c.S.GetValue(r, 0).Text}\",\"{c.S.GetValue(r, 1).Text}\",{c.S.GetValue(r, 2).Number})");
    }

    static string Drawn(Random random, string from, int least, int most)
    {
        var letters = new char[random.Next(least, most + 1)];
        for (int i = 0; i < letters.Length; i++) letters[i] = from[random.Next(from.Length)];
        return new string(letters);
    }

    /// <summary>Whether the whole text fits the pattern, by the plainest way there is.</summary>
    static bool Fits(string pattern, string text)
    {
        if (pattern.Length == 0) return text.Length == 0;
        if (pattern[0] == '*') return Fits(pattern[1..], text) || (text.Length > 0 && Fits(pattern, text[1..]));
        if (text.Length == 0) return false;
        if (pattern[0] == '?') return Fits(pattern[1..], text[1..]);
        int at = pattern[0] == '~' && pattern.Length > 1 ? 1 : 0;
        return pattern[at] == text[0] && Fits(pattern[(at + 1)..], text[1..]);
    }

    static void ListOfRandomLength()
    {
        var b = new Book();
        for (int r = 0; r < 1000; r++) b.S.SetNumber(r, 0, r + 1);
        b.F("C1", "=OFFSET(A1,0,0,RANDBETWEEN(1,1000),1)").F("D1", "=INDIRECT(\"A1:A\"&RANDBETWEEN(1,1000))").F("E1", "=SEQUENCE(RANDBETWEEN(1,1000))");
        foreach (var (at, column) in new[] { ("G", "C"), ("H", "D"), ("I", "E") }) b.F(at + "1", $"=COUNT({column}:{column})").F(at + "2", $"=SUM({column}:{column})");
        // The same with the length asked for beside the list, and a list whose length another formula draws.
        b.F("K1", "=RANDBETWEEN(1,50)").F("L1", "=SEQUENCE(K1)").F("M1", "=COUNT(L:L)-K1");
        var lengths = new HashSet<double>();
        for (int round = 0; round < 20; round++)
        {
            b.Calc();
            foreach (string at in new[] { "G", "H", "I" })
            {
                Value count = b.V(at + "1"), sum = b.V(at + "2");
                T.True(count.IsNumber && count.Number is >= 1 and <= 1000, $"{at}1: a number of values, and it is {Book.Show(count)}");
                T.True(sum.IsNumber && count.IsNumber && sum.Number == count.Number * (count.Number + 1) / 2, $"{at}2: the sum of as many, and it is {Book.Show(sum)}");
                T.True(!b.Usable(at + "1") && !b.Usable(at + "2"), "a list of random length is for viewing only");
                lengths.Add(count.Number);
            }
            b.Number("C1", 1, "the head of the list"); b.Number("M1", 0, "as many as were drawn");
        }
        T.True(lengths.Count > 30, $"the lengths are drawn afresh each time ({lengths.Count} different ones of 60)");

        // The numbers themselves: evenly spread, and none has to do with the one before it, below it or beside it, nor
        // with the one the cell held before.
        const int rows = 20000;
        var d = new Book();
        for (int r = 0; r < rows; r++) for (int c = 0; c < 3; c++) d.S.SetFormula(r, c, c < 2 ? "=RAND()" : "=RAND()+0*RAND()");
        d.F("E1", "=RANDARRAY(20000,2)").F("H1", "=RAND()=RAND()").F("I1", "=RANDARRAY(2)").F("J1", "=RANDARRAY(2)");
        d.Calc();
        var first = Columns(d, 0, 1, 2, 4, 5);
        d.Calc();
        var second = Columns(d, 0, 1, 2, 4, 5);
        foreach (var x in first.Concat(second))
        {
            double mean = x.Average(), spread = x.Select(v => (v - mean) * (v - mean)).Average();
            T.True(Math.Abs(mean - 0.5) < 5 / Math.Sqrt(12.0 * rows) && Math.Abs(spread - 1 / 12.0) < 0.004, $"evenly spread: mean {mean:0.0000}, variance {spread:0.0000}");
            T.True(x.Min() >= 0 && x.Max() < 1 && x.Distinct().Count() == rows, "from 0 up to 1, and no number twice");
            Apart(x[1..], x[..^1], "one row and the next");
            // A twentieth of them in each twentieth.
            double chi = Enumerable.Range(0, 20).Sum(k => Math.Pow(x.Count(v => (int)(v * 20) == k) - rows / 20.0, 2) / (rows / 20.0));
            T.True(chi < 55, $"as many in each twentieth: chi-square {chi:0.0} on 19");
        }
        for (int i = 0; i < first.Count; i++)
        {
            Apart(first[i], second[i], "one calculation and the next");
            for (int j = 0; j < i; j++) Apart(first[i], first[j], "one column and another");
        }
        d.Logical("H1", false, "two draws in one formula");
        T.True(d.V("I1").Number != d.V("J1").Number, "two formulas alike in two columns");
    }

    static List<double[]> Columns(Book b, params int[] columns) =>
        [.. columns.Select(c => Enumerable.Range(0, 20000).Select(r => b.S.GetValue(r, c).Number).ToArray())];

    static void Apart(double[] x, double[] y, string what)
    {
        double mx = x.Average(), my = y.Average(), xy = 0, xx = 0, yy = 0;
        for (int i = 0; i < x.Length; i++) { xy += (x[i] - mx) * (y[i] - my); xx += (x[i] - mx) * (x[i] - mx); yy += (y[i] - my) * (y[i] - my); }
        double r = xy / Math.Sqrt(xx * yy);
        T.True(Math.Abs(r) < 5 / Math.Sqrt(x.Length), $"{what} have nothing to do with each other: correlation {r:0.0000}");
    }

    static void PatternGivenUp()
    {
        const string pattern = "\"^(a+)+$\"";
        string endless = new string('a', 40) + "!";
        var b = new Book();
        b.Set("A1", endless).Set("A2", "aaa").Set("A3", "aab").F("B1", $"=REGEXTEST(A1,{pattern})").F("B2", $"=REGEXTEST(A2,{pattern})").F("B3", $"=REGEXTEST(A3,{pattern})").F("C1", "=COUNTIF(B1:B3,TRUE)");
        b.Calc();
        b.Error("B1", ErrorCode.Unsupported, "a pattern that takes too long"); b.Error("B2", ErrorCode.Unsupported, "the next text is not tried"); b.Error("C1", ErrorCode.Unsupported);
        b.Set("E1", 5);
        b.Calc();
        b.Error("B1", ErrorCode.Unsupported, "an edit elsewhere changes nothing of that"); b.Error("B2", ErrorCode.Unsupported);
        T.True(!b.W.LastRecalculated.Any(r => r.Col < 3), "and nothing of it is tried again: " + string.Join(" ", b.W.LastRecalculated.Select(r => $"{Tokenizer.ColumnLetters(r.Col)}{r.Row0 + 1}:{r.Row1 + 1}")));
        b.Set("A1", "aa");
        b.Calc();
        b.Logical("B1", true); b.Logical("B2", true, "the text that took too long has gone"); b.Logical("B3", false); b.Number("C1", 2);
        // The formula that took too long is taken away, or a row is put in first.
        foreach (string way in new[] { "cleared", "another formula", "a row put in", "a row taken out" })
        {
            var c = new Book();
            c.Set("A3", endless).Set("A5", "aaa").F("B3", $"=REGEXTEST(A3,{pattern})").F("B5", $"=REGEXTEST(A5,{pattern})").F("C5", "=IF(B5,1,2)");
            c.Calc();
            string b5 = "B5", c5 = "C5";
            switch (way)
            {
                case "cleared": c.Clear("B3"); break;
                case "another formula": c.F("B3", "=LEN(A3)"); break;
                case "a row put in": c.W.InsertRows(c.S, 0, 1); c.Set("A4", "a"); b5 = "B6"; c5 = "C6"; break;
                default: c.W.DeleteRows(c.S, 2, 1); b5 = "B4"; c5 = "C4"; break;
            }
            c.Calc();
            c.Logical(b5, true, way + ": what was given up beside it is worked out"); c.Number(c5, 1, way);
        }
    }

    static void StopDuringComparison()
    {
        // D1 and G1 differ from the file, one compared before the formula without an end and one after it; H1 agrees.
        Book Opened()
        {
            var b = new Book();
            b.W.FormulaTimeLimit = 0;
            b.W.BeginLoad();
            b.Set("A1", 1).Set("A2", 2).Set("A3", 3);
            b.Saved("D1", "=SUM(A1:A3)", Value.Num(7)).Saved("D2", "=D1*10", Value.Num(70)).Saved("F1", "=" + Endless, Value.Num(5));
            b.Saved("G1", "=SUM(A1:A3)+1", Value.Num(8)).Saved("G2", "=10*G1", Value.Num(80)).Saved("H1", "=SUM(A1:A3)*2", Value.Num(12));
            b.W.EndLoad();
            b.Calc();
            bool stopped = StoppedAfter(b.W, 100, () => b.W.VerifySaved());
            T.True(stopped, "the comparison stopped when asked");
            T.True(b.State("D1").Held && !b.State("G1").Held, "one of them was compared before the stop, the other was not");
            foreach (string at in new[] { "D1", "D2", "F1", "G1", "G2", "H1" }) T.True(!b.Usable(at), at + ": nothing counts until the comparison has run to its end");
            return b;
        }
        void Right(Book b, string what)
        {
            b.Number("D1", 7, what); b.Number("G1", 8, what);
            T.True(b.State("D1").Held && b.State("G1").Held && !b.Usable("D1") && !b.Usable("G1"), what + ": what differs from the file is on hold with the file's value");
            b.Number("D2", 70, what); b.Number("G2", 80, what); T.True(!b.Usable("D2") && !b.Usable("G2"), what + ": what reads it is for viewing only");
            b.Number("H1", 12, what); T.True(b.Usable("H1"), what + ": what agrees with the file is a result to use");
        }
        static void Told(IReadOnlyList<Difference> found, string what) =>
            T.Same(string.Join(" ", found.OrderBy(d => d.Col).Select(d => $"{d.Row},{d.Col}:{d.Saved.Number}/{d.Local.Number}")), "0,3:7/6 0,6:8/7", what);
        // The next calculation finishes the comparison, and what it found is told when it is asked for.
        var one = Opened();
        one.Clear("F1");
        one.Calc();
        Right(one, "calculated after the stop");
        Told(one.W.VerifySaved(), "the differences are not lost");
        T.Same(one.W.VerifySaved().Count, 0, "and are told once");
        // The comparison is asked for again.
        var two = Opened();
        two.Clear("F1");
        Told(two.W.VerifySaved(), "compared again after the stop");
        Right(two, "compared again after the stop");
        // Stopped twice, and an edit in between.
        var three = Opened();
        three.Set("K1", 4);
        T.True(StoppedAfter(three.W, 100, () => three.Calc()), "stopped again");
        T.True(!three.Usable("H1") && !three.Usable("D1"), "still nothing counts");
        three.Clear("F1");
        three.F("K2", "=K1*2");
        three.Calc();
        Right(three, "calculated after two stops");
        three.Number("K2", 8); T.True(three.Usable("K2"), "a formula typed since is a result to use");
        Told(three.W.VerifySaved(), "after two stops");
        // Afterwards the workbook is as any other: an edit gives new results.
        three.Set("A1", 2);
        three.Calc();
        three.Number("H1", 14); T.True(three.Usable("H1"), "an edit after it");
        three.Number("D1", 7); T.True(three.State("D1").Held, "a hold stays");
    }

    static void LongSumIsOneValue()
    {
        foreach (int terms in new[] { 10, 70, 2000 })
        {
            var b = new Book();
            b.F("C1", "=SUM(MYUDF(1))+" + string.Join("+", Enumerable.Range(1, terms).Select(i => "A" + i))).F("E1", "=SUM(C2:C9)");
            b.Calc();
            T.True(!b.Usable("C1"), "a function that is not known here");
            b.Number("E1", 0, $"the blanks below a sum of {terms} cells"); T.True(b.Usable("E1"), $"a sum of {terms} cells fills its own cell and no other");
        }
    }

    /// <summary>A result that must be right wherever it is given for use; not given for use, it may be anything.</summary>
    static void RightOrNotForUse(Book b, string a1, Value right, string what)
    {
        Value v = b.V(a1);
        bool same = v.Kind == right.Kind && (v.IsText ? v.Text == right.Text : v.Number == right.Number);
        T.True(same || !b.Usable(a1), $"{what}: {a1} should be {Book.Show(right)} or not for use, and is {Book.Show(v)}, for use");
    }

    static void ListOfRanges()
    {
        // Three worksheets named in a list, and a count in each of them: Excel fills B1:B3 with 2, 1 and 3.
        var b = new Book();
        Sheet north = b.W.AddSheet("North"), south = b.W.AddSheet("South"), west = b.W.AddSheet("West");
        b.Set("A1", 1, north).Set("A2", 2, north).Set("A1", 3, south).Set("A1", 4, west).Set("A2", 5, west).Set("A3", 6, west);
        b.Set("A1", "North").Set("A2", "South").Set("A3", "West");
        b.F("B1", "=COUNTIF(INDIRECT(\"'\"&A1:A3&\"'!A1:A9\"),\">0\")");
        b.F("D1", "=SUM(B2:B9)").F("D2", "=COUNTA(B2:B9)").F("D3", "=IF(B2=\"\",\"no data\",B2)");
        b.Calc();
        RightOrNotForUse(b, "B1", Value.Num(2), "a count for each worksheet of a list");
        RightOrNotForUse(b, "D1", Value.Num(4), "a total below it");
        RightOrNotForUse(b, "D2", Value.Num(2), "a count below it");
        RightOrNotForUse(b, "D3", Value.Num(1), "a question whether the cell below it is empty");

        // Running totals by SUBTOTAL and OFFSET.
        var c = new Book();
        for (int i = 1; i <= 4; i++) c.Set("A" + i, i);
        c.F("C1", "=SUBTOTAL(9,OFFSET(A1,0,0,ROW(A1:A4)))").F("E1", "=SUM(C2:C9)").F("E2", "=MAX(C2:C9)");
        c.Calc();
        RightOrNotForUse(c, "E1", Value.Num(19), "running totals, added up");
        RightOrNotForUse(c, "E2", Value.Num(10), "running totals, the largest");

        // A file whose list grows after it was opened.
        var d = new Book();
        Sheet dn = d.W.AddSheet("North"), ds = d.W.AddSheet("South"), dw = d.W.AddSheet("West"), de = d.W.AddSheet("East");
        d.W.BeginLoad();
        d.Set("A1", 1, dn).Set("A2", 2, dn).Set("A1", 3, ds).Set("A1", 4, dw).Set("A2", 5, dw).Set("A3", 6, dw).Set("A1", 7, de).Set("A2", 8, de);
        d.Set("A1", "North").Set("A2", "South").Set("A3", "West");
        d.S.LoadFormula(0, 1, "=COUNTIF(INDIRECT(\"'\"&TOCOL(A1:A9,1)&\"'!A1:A9\"),\">0\")", Value.Num(2), hasSaved: true, held: false, FormulaKind.Dynamic, 3, 1);
        d.S.LoadFormula(0, 3, "=SUM(B4:B9)", Value.Num(0), hasSaved: true);
        d.W.EndLoad();
        d.W.VerifySaved();
        d.Set("A4", "East");
        d.Calc();
        RightOrNotForUse(d, "D1", Value.Num(2), "a fourth worksheet in the list");

        // Every function that answers for each range, over every way to a list of ranges. The formula is not worked out,
        // so nothing may rely on the cells to its right and below.
        string[] lists =
        [
            "OFFSET(A1,0,0,ROW(A1:A3))", "OFFSET(A1:A3,0,{0,1})", "INDIRECT(\"A1:A\"&ROW(A1:A3))", "INDIRECT({\"A1:A2\",\"B1:B2\"})", "IF(1,OFFSET(A1,0,0,ROW(A1:A3)))",
            "CHOOSE(1,INDIRECT({\"A1:A2\",\"B1:B2\"}))", "CHOOSE({1,2},A1:A3,B1:B3)", "IFERROR(OFFSET(A1,{0;1},0,2),1)", "Several", "LET(x,OFFSET(A1,0,0,ROW(A1:A3)),x)",
            "LAMBDA(n,OFFSET(A1,0,0,n))(ROW(A1:A3))", "OFFSET(INDIRECT({\"A1\",\"B1\"}),0,0,2)", "IFS(TRUE,INDIRECT({\"A1:A2\",\"B1:B2\"}))", "SWITCH(1,1,OFFSET(A1,0,0,{1;2;3}))",
        ];
        string[] each =
        [
            "SUMIF(@,\">0\")", "SUMIF(A1:A3,\">0\",@)", "SUMIFS(@,A1:A3,\">0\")", "SUMIFS(A1:A3,@,\">0\")", "COUNTIF(@,\">0\")", "COUNTIFS(@,\">0\")", "COUNTIFS(A1:A3,\">0\",@,\">0\")",
            "AVERAGEIF(@,\">0\")", "AVERAGEIFS(A1:A3,@,\">0\")", "MAXIFS(@,A1:A3,\">0\")", "MINIFS(A1:A3,@,\">0\")", "COUNTBLANK(@)", "SUBTOTAL(9,@)", "SUBTOTAL(9,A1:A3,@)",
            "RANK(1,@)", "RANK.EQ(1,@)", "RANK.AVG(1,@)", "AREAS(@)", "DSUM(@,1,E1:E2)", "DCOUNT(A1:B3,1,@)", "DCOUNTA(@,1,E1:E2)", "DGET(@,1,E1:E2)", "DMAX(@,1,E1:E2)", "DMIN(@,1,E1:E2)",
            "DPRODUCT(@,1,E1:E2)", "DAVERAGE(@,1,E1:E2)", "DSTDEV(@,1,E1:E2)", "DSTDEVP(@,1,E1:E2)", "DVAR(@,1,E1:E2)", "DVARP(@,1,E1:E2)",
        ];
        foreach (string list in lists)
            foreach (string function in each)
            {
                string formula = "=" + function.Replace("@", list, StringComparison.Ordinal);
                var f = new Book();
                f.W.DefineName("Several", "=OFFSET(Sheet1!$A$1,0,0,ROW(Sheet1!$A$1:$A$3))");
                f.Set("A1", 1).Set("A2", 2).Set("A3", 3).Set("B1", 4).Set("B2", 5).Set("B3", 6).Set("E1", 1).Set("E2", 2);
                f.F("H1", formula).F("K1", "=SUM(H2:H9)").F("K2", "=COUNT(I1:J1)");
                f.Calc();
                if (f.Usable("H1") || f.S.SpillAt(0, 7) != null) continue;      // worked out here after all: then the cells beside it are what they are
                if (f.V("H1").IsError && f.V("H1").Error is not (ErrorCode.Unsupported or ErrorCode.Circular)) continue;
                T.True(!f.Usable("K1") && !f.Usable("K2"), formula + " may fill more than its own cell: a total beside it is not for use");
            }

        // One range is one range: what stands beside such a formula is left alone.
        foreach (string one in new[]
                 {
                     "=SUMIF(OFFSET(A1,0,0,3),\">0\")*SUM(MYUDF(1))", "=COUNTIF(INDIRECT(\"A1:A3\"),\">\"&SUM(MYUDF(1)))", "=SUBTOTAL(9,INDEX(A1:B3,0,1))+SUM(MYUDF(1))", "=COUNTIF(IF(E1=1,A1:A3,B1:B3),SUM(MYUDF(1)))",
                     "=SUMIFS(CHOOSE(2,A1:A3,B1:B3),A1:A3,SUM(MYUDF(1)))", "=SUM(COUNTIF(INDIRECT({\"A1:A2\",\"B1:B2\"}),\">0\"))", "=SUMPRODUCT(SUBTOTAL(9,OFFSET(A1,0,0,ROW(A1:A3))))", "=RANK(SUM(MYUDF(1)),A1:A3)",
                     "=COUNTIF(First,SUM(MYUDF(1)))",
                 })
        {
            var f = new Book();
            f.W.DefineName("First", "=Sheet1!$A$1:$A$3");
            f.Set("A1", 1).Set("A2", 2).Set("A3", 3).Set("B1", 4).Set("B2", 5).Set("B3", 6).Set("E1", 1);
            f.F("H1", one).F("K1", "=COUNT(H2:H9)").F("K2", "=COUNT(I1:J1)");
            f.Calc();
            T.True(!f.Usable("H1"), one + " is not worked out");
            T.True(f.V("K1").IsNumber && f.V("K2").IsNumber && f.Usable("K1") && f.Usable("K2"), one + " gives one value: the cells beside it are blanks like others");
        }
    }

    static void IsFormulaOfSeveral()
    {
        var b = new Book();
        b.Set("A1", 1).F("A2", "=A1+1").F("A3", "=A2+1").Set("A4", 4);
        b.F("C1", "=SUMPRODUCT(--ISFORMULA(A1:A4))").F("C2", "=SUMPRODUCT(ISFORMULA(A1:A4)*A1:A4)").F("C3", "=COUNT(FILTER(A1:A4,ISFORMULA(A1:A4),0))").F("C4", "=ISFORMULA(INDEX(A1:A4,2))");
        b.S.SetFormula(0, 4, "=ISFORMULA(A1:A4)", FormulaKind.Fixed, 4, 1);
        b.F("G1", "=ISFORMULA(A1:A4)");
        b.Calc();
        b.Number("C1", 2); b.Number("C2", 5); b.Number("C3", 2);
        RightOrNotForUse(b, "C4", Value.Bool(true), "a cell that INDEX gives back");
        foreach (string column in new[] { "E", "G" })
        {
            b.Logical(column + "1", false); b.Logical(column + "2", true); b.Logical(column + "3", true); b.Logical(column + "4", false);
            T.True(b.Usable(column + "2"), "the answers are for use");
        }
        // The cells of an old array formula hold the formula, all of them; those that a new one fills do not.
        var c = new Book();
        c.S.SetFormula(0, 0, "=ROW(1:3)", FormulaKind.Fixed, 3, 1);
        c.F("C1", "=SEQUENCE(3)").F("E1", "=ISFORMULA(A2)").F("E2", "=ISFORMULA(C2)").F("E3", "=SUMPRODUCT(--ISFORMULA(A1:A4))").F("E4", "=SUMPRODUCT(--ISFORMULA(C1:C4))");
        c.Calc();
        c.Logical("E1", true); c.Logical("E2", false); c.Number("E3", 3); c.Number("E4", 1);
        // A saved answer that was right, and a formula typed since.
        var d = new Book();
        d.W.BeginLoad();
        d.Set("A1", 1).Set("A2", 2).Set("A3", 3);
        d.S.LoadFormula(0, 1, "=SUMPRODUCT(--ISFORMULA(A1:A3))", Value.Num(0), hasSaved: true);
        d.W.EndLoad();
        d.W.VerifySaved();
        d.Calc();
        d.Number("B1", 0); T.True(d.Usable("B1"), "three typed numbers: none is a formula");
        d.F("A3", "=A1+A2");
        d.Calc();
        d.Number("B1", 1);
        d.Set("A3", 3);
        d.Calc();
        d.Number("B1", 0);
        // As an ordinary formula, and where one value is wanted: the first cell's, as for ROW; inside a function that takes ranges it is not known.
        var o = new Book();
        o.Set("A1", 1).F("A2", "=A1+1").F("B1", "=A1").Set("B2", 2);
        o.S.SetFormula(4, 3, "=ISFORMULA(A1:A2)", FormulaKind.Ordinary, 1, 1);
        o.S.SetFormula(5, 3, "=ISFORMULA(B1:B2)", FormulaKind.Ordinary, 1, 1);
        o.S.SetFormula(6, 3, "=SUM(IF(ISFORMULA(A1:A2),1,0))", FormulaKind.Ordinary, 1, 1);
        o.Calc();
        o.Logical("D5", false); o.Logical("D6", true);
        RightOrNotForUse(o, "D7", Value.Num(0), "ISFORMULA of two cells inside IF and SUM of an ordinary formula");
        // More cells than an array may hold.
        o.F("F1", "=SUMPRODUCT(--ISFORMULA(A:A))");
        o.Calc();
        RightOrNotForUse(o, "F1", Value.Num(1), "a whole column");
    }
}
