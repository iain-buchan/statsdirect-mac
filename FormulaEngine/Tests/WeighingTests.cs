using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// The last figure of a calculated number may be another in Excel: a slope of 1 here is 0.99999999999999989 there, the cube root of 27 a hair
/// below 3. The number itself is for use. What is chosen by it is for viewing only where another last figure would choose otherwise (Weighing.cs).
/// Excel's answers in the comments are those of both, Excel for Windows and Excel for Mac, asked on 30 December 2026; more of them are in
/// excel-whole-steps.txt and excel-whole-numbers.txt.
/// </summary>
static class WeighingTests
{
    public static void All()
    {
        T.Run("a choice by the last figure of a calculated number is for viewing only", Choices);
        T.Run("numbers that are the same in Excel, or rounded first, may choose", Firm);
        T.Run("every use of one such number and of two, held against all the numbers that may stand in their places", Pairs);
        T.Run("a choice by such a number in other cells, in names and in functions of one's own", Handed);
        T.Run("what such a choice gives stays out of use in the cells that read it, and in the cells it may fill", Readers);
        T.Run("selection among close neighbours, its address and its readers", CloseNeighbours);
        T.Run("a slope of 1, OFFSET by it, and the numbers it was worked out from changed there and back", ThereAndBack);
        T.Run("a file's result, whether it agrees or not, does not make such a choice one for use", FromFiles);
        T.Run("SUMPRODUCT and combined masks", CombinedMasks);
        T.Run("SUMPRODUCT and SUM with numeric column comparisons and changes of membership", ProductTests);
        T.Run("both ends of a group of near ties in a percent rank", PercentRankTies);
        T.Run("changed ties in calculated columns and readers of their ranks", ChangedTies);
        T.Run("dense numeric criteria keep the answers and marks of individual cell comparisons", DenseCriteria);
        T.Run("distinct thresholds with the same filtered observations and changing weights", FilteredCuts);
        T.Run("repeated numeric cuts retain the same rows, totals, checks and readers", RepeatedCuts);
        T.Run("scalar conditional sums respect the array memory limit", ScalarSumBudget);
        T.Run("repeated MAXIFS and MINIFS preserve ties, edits and analytical eligibility", RepeatedExtremes);
        T.Run("one extrema range keeps its own sort and reuses it for close ties", OneExtremeRange);
        T.Run("short standard deviation rows preserve precision and holds", ShortRowKeys);
        T.Run("nearby conditional measures and their readers", CloseGroups);
        T.Run("close winners remain protected through readers", CloseWinners);
        T.Run("products in arrays preserve measurements and check selections", ProductArrays);
        T.Run("cancelling worksheet products and their readers", CancellingProducts);
        T.Run("a rounding residue cannot add an observation to signed ranks", SignedRankZero);
        T.Run("scaled worksheet totals", ScaledTotals);
        T.Run("amplified product rounding is held through linked cells and arrays", CloseProducts);
        T.Run("separate product arguments protect criterion boundaries", SumProductChoices);
        T.Run("criterion helpers retain sensitivity through text and dependent reads", CriterionHelper);
        T.Run("threshold midpoints protect readers and preserve coarse rounding", ThresholdMidpoints);
        T.Run("numeric comparisons retain Excel text at the decimal boundaries", NumericCriteriaText);
        T.Run("MAXIFS and MINIFS replace promoted winners after value edits", WarmExtremes);
        T.Run("overlapping MAXIFS and MINIFS keep bounded row positions across edits", OverlappingExtremes);
        T.Run("whole columns, long chains and many rows with such numbers", Many);
        T.RunLong("a worksheet with such numbers is the same however it came about", HoweverItCameAbout);
        T.RunLong("what is kept of long columns is a short way to the same answers and marks", ShortWay);
        T.RunLong("in every place of every function: where a hair changes the answer, and where it does not", EveryPlace);
        T.RunLong("how far the last figures of Excel's answers lie away, and how far a number is moved", Reached);
        T.RunLong("ten thousand answers with the last figures that Excel has, wherever they may decide", AgainstExcel);
        T.RunLong("fourteen thousand formulas in which such a number decides, or decides nothing, asked of Excel", AskedInPlace);
    }

    /// <summary>Formulas with one number as Excel's answer: of excel-last-figures.txt and excel-more-figures.txt (Excel for Windows) with the cells they read, and of excel-everyday.txt (Excel for Mac).</summary>
    static (List<(string At, double Holds)> Cells, List<(string Formula, double Excel, double Beside, bool Exact)> Formulas) Answers(bool everyday)
    {
        var plain = System.Globalization.CultureInfo.InvariantCulture;
        var cells = new List<(string, double)>();
        var formulas = new List<(string, double, double, bool)>();
        foreach (string file in everyday ? new[] { "excel-everyday.txt" } : ["excel-last-figures.txt", "excel-more-figures.txt"])
        foreach (string line in File.ReadLines(System.IO.Path.Combine(AppContext.BaseDirectory, file)))
        {
            if (line.Length == 0 || line[0] == '#') continue;
            string[] parts = line.Split('\t');
            if (everyday)
            {
                if (parts.Length > 2 && parts[0] == "-" && double.TryParse(parts[2], plain, out double answer)) formulas.Add((parts[1], answer, 0, false));
            }
            else if (parts[0].StartsWith("cell ", StringComparison.Ordinal)) cells.Add((parts[0][5..], double.Parse(parts[1], plain)));
            else if (double.TryParse(parts[1], plain, out double excel))
                formulas.Add((parts[0], excel, double.Parse(parts.Length > 2 ? parts[2] : excel.ToString("G15", plain), plain), parts.Length > 2));
        }
        return (cells, formulas);
    }

    /// <summary>
    /// Excel's answers lie within the stretch over which the looks move those here; and a total or a percentile is Excel's to the last bit in the first of them.
    /// Outside lie the last figures of texts, which the functions for complex numbers give, and one power beyond 1E306.
    /// </summary>
    static void Reached()
    {
        string[] known = ["IMREAL(IMEXP(COMPLEX(0,", "SERIESSUM(0.1,-307,1,1)"];
        int outsideOnPurpose = 0;
        var outside = new SortedDictionary<string, List<(double By, string Tell)>>(StringComparer.Ordinal);
        int asked = 0, all = 0, places = Math.Max(1, Environment.ProcessorCount - 2);
        // FORMULA_TEST_SHARES: a file for every answer: how far Excel's lies from the one here as a share of the stretch, that stretch in units of the last figure, and whether the answer is a short number.
        var shares = Environment.GetEnvironmentVariable("FORMULA_TEST_SHARES") is { Length: > 0 } ? new System.Collections.Concurrent.ConcurrentBag<string>() : null;
        foreach (bool everyday in new[] { false, true })
        {
            var (cells, formulas) = Answers(everyday);
            Parallel.For(0, places, place =>
            {
                var b = new Book();
                foreach (var (at, holds) in cells) b.Set(at, holds);
                for (int k = place; k < formulas.Count; k += places)
                {
                    var (formula, excel, _, exact) = formulas[k];
                    Value ours = b.Eval("=" + formula);
                    if (!ours.IsNumber || !b.Usable("Z100")) continue;
                    Interlocked.Increment(ref asked);
                    if (ours.Number == excel && shares == null) continue;
                    double low = ours.Number, high = low;
                    // The coarse looks, the second and the third, go further on purpose.
                    for (int look = EvalContext.Totals; look < EvalContext.Parted + 16; look += look == EvalContext.Totals ? 3 : 1)
                    {
                        if (look is EvalContext.Together or EvalContext.Beside) continue;
                        Value moved = b.W.Calc.InLook(look, b.S, 99, 25);
                        if (moved.Kind == ValueKind.Array) moved = moved.AsArray.Get(0);
                        if (moved.IsNumber) (low, high) = (Math.Min(low, moved.Number), Math.Max(high, moved.Number));
                    }
                    double off = Math.Abs(excel - ours.Number), reach = excel < ours.Number ? ours.Number - low : high - ours.Number;
                    shares?.Add($"{(reach > 0 ? off / reach : off > 0 ? 9E99 : 0):G4}\t{reach / (Math.BitIncrement(Math.Abs(ours.Number)) - Math.Abs(ours.Number)):G4}\t{(exact ? "short" : everyday ? "mac" : "any")}\t{ours.Number:R}\t{excel:R}\t{formula}");
                    if (excel >= low && excel <= high) continue;
                    if (Array.Exists(known, start => formula.StartsWith(start, StringComparison.Ordinal))) { Interlocked.Increment(ref outsideOnPurpose); continue; }
                    lock (outside)
                    {
                        all++;
                        string by = formula.IndexOf('(') is > 0 and int open ? formula[..open] : "a power";
                        if (by == "INDEX") by = formula[6..Math.Max(6, formula.IndexOf('(', 6))];
                        if (!outside.TryGetValue(by, out var list)) outside[by] = list = [];
                        list.Add((reach > 0 ? off / reach : double.PositiveInfinity, $"{off / (Math.BitIncrement(Math.Abs(ours.Number)) - Math.Abs(ours.Number)):G4} units, {formula} = {ours.Number:R}, Excel {excel:R}{(everyday ? " (Mac)" : "")}"));
                    }
                }
            });
        }
        if (shares != null) File.WriteAllLines(Environment.GetEnvironmentVariable("FORMULA_TEST_SHARES")!, shares);
        var tell = new System.Text.StringBuilder();
        int each = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_TELL"), out int n) ? n : 1;
        foreach (var (by, list) in outside)
        {
            list.Sort((x, y) => y.By.CompareTo(x.By));
            tell.Append($"\n    {by} {list.Count}");
            foreach (var one in list.GetRange(0, Math.Min(each, list.Count))) tell.Append($"\n      {one.By:G3} times as far: {one.Tell}");
        }
        T.Note($"{asked} answers held against the numbers that Excel has. {outsideOnPurpose} lie outside for a listed reason.");
        T.Same(outsideOnPurpose, 13, "answers that lie outside for a listed reason");
        T.True(all == 0, $"{all} of Excel's numbers lie outside:{tell}");
    }

    /// <summary>
    /// Some 27,500 formulas with the last figures that Excel for Windows has (excel-last-figures.txt, excel-more-figures.txt), each in the places where they may decide.
    /// Every such use is worked out twice, with the formula and with Excel's own number in its place. Where the two come out otherwise, the first must not be for use.
    /// </summary>
    static void AgainstExcel()
    {
        const string theirs = "$BA$1", target = "$BB$1";
        string[] ofAll = ["IF(X=Y,1,2)", "IF(X>Y,1,2)", "IF(X<Y,1,2)", "SIGN(X-Y)", "IFERROR(MATCH(X,$BB$1:$BB$2,0),0)", "DELTA(X,Y)", "COUNTIF($BB$1,X)"];
        string[] ofShort = ["IF(X-Y=0,1,2)", "OFFSET($BC$5,X-Y,0)", "INT(X)", "INT(X-Y)", "ROUND((X-Y)*1E15,0)", "IF(X-Y,1,2)"];
        string[] ofShares = ["CHOOSE(X/Y+1,1,2,3)", "TRUNC(X/Y)", "MOD(X,Y)"];
        var (cells, formulas) = Answers(everyday: false);
        int asked = 0, held = 0, alike = 0, all = 0, rests = 0, places = Math.Max(1, Environment.ProcessorCount - 2);
        var missed = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        Parallel.For(0, places, place =>
        {
            var b = new Book();
            foreach (var (at, holds) in cells) b.Set(at, holds);
            for (int i = 0; i < 9; i++) b.S.SetNumber(i, 54, i + 1);                // BC1:BC9
            for (int k = place; k < formulas.Count; k += places)
            {
                var (formula, excel, y, exact) = formulas[k];
                b.S.SetNumber(0, 52, excel);
                b.S.SetNumber(0, 53, y);
                foreach (string use in exact ? y != 0 ? [.. ofAll, .. ofShort, .. ofShares] : [.. ofAll, .. ofShort] : ofAll)
                {
                    Value ours = b.Eval("=" + use.Replace("Y", target).Replace("X", formula));
                    bool usable = b.Usable("Z100");
                    Value own = b.Eval("=" + use.Replace("Y", target).Replace("X", theirs));
                    Interlocked.Increment(ref asked);
                    if (ours.Kind == own.Kind && (ours.Number == own.Number || use == "MOD(X,Y)" && Math.Abs(ours.Number - own.Number) <= 1E-9 * Math.Abs(y)))
                    {
                        Interlocked.Increment(ref alike);
                        if (!usable) Interlocked.Increment(ref held);
                    }
                    // What a payment series leaves at its own rate says how far that is off, no more: 3.3721337E-08 here and 3.3721262E-08 in Excel, here 1E15 times as large.
                    else if (use == "ROUND((X-Y)*1E15,0)" && formula.StartsWith("NPV(IRR(", StringComparison.Ordinal) && Math.Abs(ours.Number - own.Number) <= 1E-5 * Math.Abs(own.Number)) Interlocked.Increment(ref rests);
                    else if (usable)
                        lock (missed)
                        {
                            all++;
                            string by = formula.IndexOf('(') is > 0 and int open ? formula[..open] : "a power";
                            if (!missed.TryGetValue(by, out var list)) missed[by] = list = [];
                            list.Add($"{use} of {formula}: {Book.Show(ours)}, with Excel's {excel:R} beside {y:R} {Book.Show(own)}");
                        }
                }
            }
        });
        T.Note($"{asked} uses of Excel's own last figures; in {asked - alike} of them they choose otherwise. {held} of the others are for viewing only.");
        var tell = new System.Text.StringBuilder();
        int each = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_TELL"), out int n) ? n : 2;
        foreach (var (by, list) in missed)
        {
            list.Sort(StringComparer.Ordinal);
            tell.Append($"\n    {by} {list.Count}");
            foreach (string one in list.GetRange(0, Math.Min(each, list.Count))) tell.Append("\n      " + one);
        }
        T.True(all == 0 && rests < 30, $"{all} are for use though Excel's last figures choose otherwise:{tell}");
    }

    /// <summary>The cells of the review: C1 is a slope of 1 that Excel shows as 1 and holds as 0.99999999999999989, or 1.0000000000000002 with 15 in B1.</summary>
    static Book Cells()
    {
        var b = new Book();
        double[] a = [3, 8, 1, 9, 2, 5, 6, 4, 7];
        for (int i = 0; i < 9; i++) b.S.SetNumber(i, 0, a[i]);
        for (int i = 0; i < 5; i++) b.S.SetNumber(i, 1, 10 * (i + 1));
        b.F("C1", "=INDEX(LINEST(B1:B5,B1:B5),1,1)").F("C2", "=SLOPE(B1:B5,B1:B5)").F("D1", "=C1").F("D2", "=D1").F("D3", "=IFERROR(D2,0)");
        b.Set("J1", 0.7).Set("J2", 0.2).Set("J3", 0.1).Set("K1", 27).Set("K2", 81).Set("K3", 8).Set("ZA1", 5000000000000001).Set("ZA2", -5000000000000000);
        b.Calc();
        return b;
    }

    /// <summary>
    /// Formulas that make a choice by a calculated number, with Excel's answers (excel-choices.txt). Those of the first groups had another answer than Excel's here, for
    /// use, before this engine looked at the last figures: none may have one now. In the others the last figures decide nothing: they are to stay for use.
    /// </summary>
    static void AskedInPlace()
    {
        var plain = System.Globalization.CultureInfo.InvariantCulture;
        var cells = new List<(string At, string Holds)>();
        var formulas = new List<(string Group, string Formula, string Excel)>();
        string group = "";
        foreach (string line in File.ReadLines(System.IO.Path.Combine(AppContext.BaseDirectory, "excel-choices.txt")))
        {
            if (line.Length == 0) continue;
            int tab = line.IndexOf('\t');
            if (line[0] == '#') group = line[1..].Trim();
            else if (line.StartsWith("cell ", StringComparison.Ordinal)) cells.Add((line[5..tab], line[(tab + 1)..]));
            else formulas.Add((group, line[..tab], line[(tab + 1)..]));
        }
        bool Same(Value ours, string excel) => ours.Kind switch
        {
            // The rest that a payment series leaves at its own rate is another one in Excel from the fourth figure on: it says how far the rate is off, no more.
            ValueKind.Number => double.TryParse(excel, plain, out double x) && Math.Abs(x - ours.Number) <= Math.Max(1E-12, 1E-11 * Math.Max(Math.Abs(x), Math.Abs(ours.Number))),
            ValueKind.Text => excel == $"\"{ours.Text}\"",
            ValueKind.Boolean => excel == (ours.Number != 0 ? "TRUE" : "FALSE"),
            _ => false,
        };
        int wrong = 0, held = 0, lost = 0, controls = 0, places = Math.Max(1, Environment.ProcessorCount - 2);
        var tell = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        Parallel.For(0, places, place =>
        {
            var b = new Book();
            foreach (var (at, holds) in cells)
                if (holds[0] == '=') b.F(at, holds); else b.Set(at, double.Parse(holds, plain));
            for (int k = place; k < formulas.Count; k += places)
            {
                var (of, formula, excel) = formulas[k];
                Value ours = b.Eval("=" + formula, "ZZ1000");
                bool usable = b.Usable("ZZ1000"), control = of.StartsWith("control", StringComparison.Ordinal) || of is "ident ABS<" or "ident ROUND";
                if (control) Interlocked.Increment(ref controls);
                string what;
                if (usable && !Same(ours, excel)) { Interlocked.Increment(ref wrong); what = "for use and not as Excel"; }
                else if (usable) continue;
                else if (control) { Interlocked.Increment(ref lost); what = "not for use, though nothing turns on the last figure"; }
                else { Interlocked.Increment(ref held); continue; }
                lock (tell)
                {
                    if (!tell.TryGetValue(what + " · " + of, out var list)) tell[what + " · " + of] = list = [];
                    list.Add($"{formula} = {Book.Show(ours)}, Excel {excel}");
                }
            }
        });
        int each = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_TELL"), out int n) ? n : 2;
        var text = new System.Text.StringBuilder();
        foreach (var (what, list) in tell) text.Append($"\n    {what} {list.Count}").Append(string.Concat(list.GetRange(0, Math.Min(each, list.Count)).ConvertAll(one => "\n      " + one)));
        T.Note($"{formulas.Count - controls} choices that Excel made otherwise: {held} for viewing only. {controls} that turn on no last figure: {lost} for viewing only.");
        // Two counts beside a limit that is 0.01 away, of 14 figures; seven rates that are held against 1E-9; and two products held against logarithms to six places.
        T.True(wrong == 0 && lost <= 11, $"{wrong} for use and not as Excel, {lost} out of use without need:{text}");
    }

    static void Ask(Book b, bool usable, params string[] cases)
    {
        var faults = new List<string>();
        foreach (string line in cases)
        {
            int mark = line.LastIndexOf(" -> ", StringComparison.Ordinal);
            string formula = line[..mark], wanted = line[(mark + 4)..];
            var v = b.Eval("=" + formula);
            string found = v.Kind switch
            {
                ValueKind.Text => v.Text,
                ValueKind.Array => Book.Show(v),
                ValueKind.Boolean => v.Number != 0 ? "TRUE" : "FALSE",
                ValueKind.Number => v.Number.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                _ => Book.Show(v),
            };
            if (found != wanted || b.Usable("Z100") != usable) faults.Add($"={formula}: {found}{(b.Usable("Z100") ? "" : ", for viewing only")}; wanted {wanted}{(usable ? "" : ", for viewing only")}");
        }
        T.True(faults.Count == 0, $"{faults.Count} of {cases.Length}: {string.Join("; ", faults)}");
    }

    static void Choices()
    {
        T.Covers("OFFSET CHOOSE ROWS COLUMNS MID REPT MATCH XMATCH VLOOKUP XLOOKUP SIGN DELTA MOD IF RANK MUNIT TAKE COMBIN QUOTIENT");
        var b = Cells();
        Ask(b, false,
            // Excel: 3, the cell itself.
            "OFFSET(A1,C1,0) -> 8", "OFFSET(A1,INDEX(LINEST(B1:B5,B1:B5),1,1),0) -> 8", "OFFSET(A1,SUM(0.7,0.2,0.1),0) -> 8", "OFFSET(A1,SUM(J1:J3),0) -> 8",
            // Excel: 8.
            "OFFSET(A1,8^(1/3),0) -> 1", "OFFSET(A1,POWER(8,1/3),0) -> 1", "OFFSET(A1,K3^(1/3),0) -> 1",
            // A choice was made before, and what follows is exact.
            "OFFSET(A1,CHOOSE(8^(1/3),1,0),0) -> 3", "OFFSET(A1,ROUND(CHOOSE(8^(1/3),1,2),0),0) -> 1", "OFFSET(A1,ROWS(CHOOSE(8^(1/3),A1,A1:A2)),0) -> 1",
            "OFFSET(A1,COLUMNS(CHOOSE(8^(1/3),A1,A1:B1)),0) -> 1", "ROUND(CHOOSE(8^(1/3),1,2),0) -> 2", "INT(CHOOSE(8^(1/3),1,2)) -> 2",
            // A difference of two such numbers is made larger afterwards: 1.0625 here is 0.95148 in Excel.
            "OFFSET(A1,1.0625+(C1-1)*1E15,0) -> 8", "OFFSET(A1,(C1-1)*1E16,0) -> 3", "OFFSET(A1,1+ROUND((C1-1)*1E16,0),0) -> 8", "OFFSET(A1,1+SIGN(C1-1),0) -> 8",
            "SIGN(C1-1) -> 0", "ROUND((C1-1)*1E16,0) -> 0", "INT(C1-1) -> 0", "ABS(C1-1)>0 -> FALSE",
            // Two such numbers, one of them a hair below and the other above or as it is here.
            "OFFSET(A1,C1-C2+1,0) -> 8", "OFFSET(A1,D2-C2+1,0) -> 8", "SIGN(27^(1/3)-81^(1/4)) -> 0", "DELTA(27^(1/3),81^(1/4)) -> 1", "MOD(27^(1/3),81^(1/4)) -> 0",
            "MATCH(27^(1/3),VSTACK(81^(1/4),5),0) -> 1", "XMATCH(27^(1/3),VSTACK(81^(1/4),5)) -> 1", "RANK(D2,C1:C2) -> 1",
            // What is looked for is exactly the number: #N/A in Excel.
            "MATCH(SUM(0.1,0.2,0.3),{0.6},0) -> 1", "VLOOKUP(27^(1/3),A1:B5,1,FALSE) -> 3", "XLOOKUP(27^(1/3),A1:A9,A1:A9,-1) -> 3", "MATCH(27^(1/3),A1:A9,0) -> 1",
            // The number is cut at once: 11, a, xx in Excel.
            "CHOOSE(8^(1/3),11,12) -> 12", """MID("abc",8^(1/3),1) -> b""", """REPT("x",27^(1/3)) -> xxx""", "QUOTIENT(27^(1/3),1) -> 3", "COMBIN(6,27^(1/3)) -> 20",
            "SUM(MUNIT(27^(1/3))) -> 3", "SUM(TAKE(A1:A9,27^(1/3))) -> 12", "MOD(K1^(1/3),3) -> 0",
            // Wrong in Excel.
            """IF(SUM(J1:J3)-1=0,"right","wrong") -> right""", """IF((SUM(J1:J3)-1)*1=0,"right","wrong") -> right""", """IFS(SUM(J1:J3)-1=0,"right",TRUE,"wrong") -> right""",
            """SWITCH(SUM(J1:J3)-1,0,"right","wrong") -> right""", """CHOOSE(1+(SUM(J1:J3)-1=0),"wrong","right") -> right""",
            // Excel's total of such numbers is 0.
            "IF(SUM(ZA1:ZA2)=0,999,1) -> 1", "SIGN(SUM(ZA1:ZA2)*2) -> 1",
            // Excel's power is 0 here, and with it what it was multiplied by.
            "IF(FV(-0.5,1075,0,-(2^1023))*2^52=0,999,1) -> 1", "IF(SERIESSUM(1E-200,2,1,{1E300})*1E100=0,999,1) -> 1",
            // One decides that another is in doubt, an error among them.
            "IFERROR(OFFSET(A1,C1,0),0) -> 8", "IFERROR(N(OFFSET(A1,C1,0)),0) -> 8", "N(OFFSET(A1,C1,0)) -> 8", "IFERROR(1/(C1-1),0) -> 0", "IFERROR(MATCH(27^(1/3),{1,2,3},0),0) -> 3",
            "COUNT(OFFSET(A1,0,0,8^(1/3),1)) -> 2", "SUM(OFFSET(A1,0,0,1,8^(1/3))) -> 13", "COUNT(OFFSET(A1,(C1-1)*1E16,0)) -> 1", "ISERROR(1/(C1-1)) -> TRUE");
        // Whether something is a number or an error is a choice too.
        for (int i = 1; i <= 11; i++) b.Set($"N{i}", 3.83).Set($"O{i}", i);
        b.F("F1", "=27^(1/3)").F("F2", "=81^(1/4)").Set("F3", 3).Set("G1", 1.0000000253).Calc();
        Ask(b, false,
            "COUNT(1/(27^(1/3)-3)) -> 0", "TYPE(1/(C1-1)) -> 16", "IFERROR(ACOS(C1),9) -> 0", "IFERROR(SQRT(C1-1),9) -> 0", "IFERROR(LN(C1-1),9) -> 9", "IFERROR(PERCENTILE(B1:B5,C1),9) -> 50",
            "IFERROR(NORM.DIST(1,0,C1-1,TRUE),9) -> 9", "IFERROR(PERCENTOF(C1,C1-D1*81^(1/4)/3),9) -> 9", "CHOOSE(1+STEYX({24.7;24.7;12.7},{9.7;9.7;8.5}),11,12) -> 11",
            // Excel's mean of 3.83 eleven times lies beside 3.83, by which it may have a number for each of these: CORREL({0.1,0.1,0.1},{1,2,3}) is 0 there.
            "IFERROR(CORREL(N1:N11,O1:O11),9) -> 9", "IFERROR(RSQ(O1:O11,N1:N11),9) -> 9", "IFERROR(SLOPE(O1:O11,N1:N11),9) -> 9", "IFERROR(INTERCEPT(O1:O11,N1:N11),9) -> 9", "IFERROR(STEYX(O1:O11,N1:N11),9) -> 9",
            "IFERROR(FORECAST(2,O1:O11,N1:N11),9) -> 9", "IFERROR(SKEW(N1:N11),9) -> 9", "IFERROR(SKEW.P(N1:N11),9) -> 9", "IFERROR(KURT(N1:N11),9) -> 9", "IFERROR(F.TEST(N1:N11,O1:O11),9) -> 9",
            "IFERROR(Z.TEST(N1:N11,3),9) -> 9", "IFERROR(T.TEST(N1:N11,N1:N11,2,2),9) -> 9", "IFERROR(T.TEST({1.1;2.1;3.1},{1;2;3},2,1),9) -> 9",
            // Two calculated numbers that are one here and two in Excel, or one calculated and one typed.
            "ROWS(UNIQUE(F1:F3)) -> 1", "ROWS(UNIQUE(VSTACK(27^(1/3),3))) -> 1", "RANK(3,F1:F3) -> 1", "GESTEP(27^(1/3),81^(1/4)) -> 1", "GESTEP(27^(1/3),3) -> 1", "AGGREGATE(13,4,F1:F3) -> 3",
            "DELTA(27^(1/3),3) -> 1", "ROWS(GROUPBY(F1:F3,F1:F3,SUM,0,0)) -> 1",
            // Two spreads that are 0 here: only one of them is in Excel. And three such numbers, of which two make one side.
            "GESTEP(AVEDEV({0.61;0.61;0.61;0.61}),AVEDEV({0.6;0.6;0.6;0.6;0.6;0.6;0.6;0.6;0.6;0.6;0.6})) -> 1",
            "MATCH(AVEDEV({0.61;0.61;0.61;0.61}),HSTACK(-1,AVEDEV({0.6;0.6;0.6;0.6;0.6;0.6;0.6;0.6;0.6;0.6;0.6})),1) -> 2", "IF(HYPGEOM.DIST(0,2,3,5,FALSE)>COT(ACOT(0.1)),1,2) -> 2",
            // 18 or 19 counted: at the end of the distribution both have nearly the same chance.
            "BINOM.DIST(6859^(1/3),20,0.3,TRUE) -> 0.9999999983379662", "POISSON.DIST(6859^(1/3),3,TRUE) -> 0.9999999994411638",
            // What is chosen after a function that has both an end of its range and a margin of its own.
            "SWITCH(ACOSH(G1),0.000224944437589574,1,2) -> 2", "MATCH(COT(PI()/4)*3,A1:A9,0) -> #N/A",
            """IF(CONVERT(-18,"C","F")=-0.4,1,2) -> 1""", "IF(POWER(4096,0.75)<512,1,2) -> 2",
            // One number of a list, and one that lies beside it.
            "COUNT(1/(GROWTH({6;1.2;0.24;0.048},{0;1;2;3},3)-T.DIST.2T(T.INV.2T(0.048,2),2))) -> 1");
        // Two numbers out of two regressions are 0 here. They are tried apart, however many others the regressions gave.
        static string Explained(int k) => $"INDEX(LINEST({{{k % 17}.3;{k % 23}.1;{k % 17}.3}},{{1;2;3}},TRUE,TRUE),5,1)";
        var alike = new List<string>();
        for (int i = 1; i <= 400; i++)
        {
            if (Explained(i) == Explained(7 * i + 5)) continue;
            string two = $"IF({Explained(i)}={Explained(7 * i + 5)},1,2)";
            if (b.Eval("=" + two).Number != 1 || b.Usable("Z100")) alike.Add(two);
        }
        T.True(alike.Count == 0, $"{alike.Count} of 400 are for use: {string.Join("; ", alike.GetRange(0, Math.Min(alike.Count, 3)))}");
    }

    static void Firm()
    {
        var b = Cells();
        for (int i = 0; i < 9; i++) b.F($"E{i + 1}", $"=AVERAGE(A{i + 1},A{i + 1}*1.1,0.3)");
        b.Set("H1", 5).Set("H2", 5).Set("H3", 5);
        Ask(b, true,
            // The numbers themselves.
            "C1 -> 1", "C2 -> 1", "INDEX(LINEST(B1:B5,B1:B5),1,1) -> 1", "27^(1/3) -> 3", "SUM(0.7,0.2,0.1) -> 1", "C1*2+1 -> 3", "MAX(C1:C2) -> 1",
            // Rounded before the choice.
            "OFFSET(A1,ROUND(C1,8),0) -> 8", "OFFSET(A1,ROUND(C1,0),0) -> 8", "OFFSET(A1,ROUND(SUM(0.7,0.2,0.1),0),0) -> 8", "OFFSET(A1,ROUND(8^(1/3),9),0) -> 1", "CHOOSE(ROUND(8^(1/3),0),11,12) -> 12", "BINOM.DIST(ROUND(6859^(1/3),0),20,0.3,TRUE) -> 0.9999999999651321",
            """IF(ROUND(SUM(J1:J3)-1,9)=0,"right","wrong") -> right""", "SIGN(ROUND(C1-1,9)) -> 0", "MATCH(ROUND(27^(1/3),9),A1:A9,0) -> 1",
            // Far from a step.
            "OFFSET(A1,C1*0.5,0) -> 3", "OFFSET(A1,C1/2,0) -> 3", "IF(C1>0.5,1,0) -> 1", "OFFSET(A1,1.5*C1,0) -> 8", """REPT("x",27^(1/3)+0.5) -> xxx""",
            // Whole numbers and what is typed: the same in every program.
            "OFFSET(A1,1,0) -> 8", "OFFSET(A1,SUM(1,1),0) -> 1", "OFFSET(A1,AVERAGE(1,3),0) -> 1", "OFFSET(A1,(0.3-0.2)*10,0) -> 3", "OFFSET(A1,SQRT(4),0) -> 1", "OFFSET(A1,2^2,0) -> 2", "OFFSET(A1,9^0.5,0) -> 9",
            "CHOOSE(SUM(1,1),11,12) -> 12", "IF(STDEV(H1:H3)=0,1,2) -> 1", "IF(SUM(B1:B5)=150,1,2) -> 1", "MATCH(AVERAGE(B1:B5),B1:B5,0) -> 3",
            // Fifteen figures decide in Excel too.
            "SUM(J1:J3)=1 -> TRUE", "8^(1/3)=2 -> TRUE", "27^(1/3)=3 -> TRUE", "K1^(1/3)=K2^(1/4) -> TRUE", "LN(EXP(1))=1 -> TRUE", "INDEX(FILTER(A1:A9,(A1:A9)^1>=27^(1/3)*1),1) -> 3", "IF(C1=1,1,0) -> 1", "SUM(0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1,0.1)=1 -> TRUE", "SUM(J1:J3)-1 -> 0",
            // Functions that take a hair below a whole number for whole.
            "INDEX(A1:A9,C1) -> 3", "INDEX(A1:A9,27^(1/3)) -> 1", """LEFT("abc",8^(1/3)) -> ab""", "INT(8^(1/3)) -> 2", "TRUNC(27^(1/3)) -> 3", "ROUNDDOWN(27^(1/3),0) -> 3", "CEILING(27^(1/3),1) -> 3", "DAY(DATE(2026,12,27^(1/3))) -> 3",
            // What only counts or asks for the place.
            "COUNT(C1) -> 1", "ROW(C1) -> 1", "COUNTA(C1:C2) -> 2", "ISNUMBER(C1) -> TRUE", "ROWS(C1:C2) -> 2", "IF(COUNT(C1:C2)=2,1,0) -> 1", "IF(ISERROR(C1),1,0) -> 0", "IFERROR(C1,7) -> 1",
            // A number is found again among those it was taken from.
            "MATCH(MAX(E1:E9),E1:E9,0) -> 4", "MATCH(E3,E1:E9,0) -> 3", "RANK(E3,E1:E9) -> 9", "INDEX(A1:A9,MATCH(MIN(E1:E9),E1:E9,0)) -> 1", "XMATCH(LARGE(E1:E9,2),E1:E9) -> 2", "LET(m,MAX(E1:E9),IF(m=MAX(E1:E9),1,0)) -> 1",
            "IF(27^(1/3)-27^(1/3)=0,1,2) -> 1", "LET(x,27^(1/3),x-x) -> 0", "LET(x,27^(1/3),OFFSET(A1,x-x,0)) -> 3", "OFFSET(A1,D2-C1,0) -> 3", "SUMPRODUCT((E1:E9>2)*1) -> 7",
            // Degrees of freedom are counted, not calculated.
            "INDEX(LINEST(A1:A5,B1:B5,TRUE,TRUE),4,2) -> 3", "IF(INDEX(LINEST(A1:A5,B1:B5,TRUE,TRUE),4,2)=3,1,0) -> 1");
        // What many numbers leave is known where they are, however small it is beside them all.
        b.Set("L1", 1E12);
        for (int i = 2; i < 1000; i++) b.Set($"L{i}", 0);
        b.Set("L1000", -999999999999.99);
        Ask(b, true, "IF(SUM(L1:L1000)=0,999,1) -> 1", "SIGN(SUM(L1:L1000)) -> 1", "IF(SUMPRODUCT(L1:L1000)=0,999,1) -> 1", "IF(AVERAGE(L1:L1000)=0,999,1) -> 1", "SUM(ZA1:ZA2)*2 -> 2",
            "IFERROR(FV(-0.5,1075,0,-(2^1023))*2^52,7) -> 1", "IFERROR(SERIESSUM(1E-200,2,1,{1E300})*1E100,7) -> 1", "IF(SERIESSUM(0.1,322,1,{1E300})*1E22=0,999,1) -> 1", "IFERROR(PV(-0.5,1000,0,2^-1000)*0,7) -> 0", "IF(FV(0.05,10,0,-100)>162,1,2) -> 1");
        // A number, or an error, whatever the last figures are.
        Ask(b, true,
            "COUNT(1/C1) -> 1", "COUNT(LN(E1:E9)) -> 9", "TYPE(C1*2) -> 1", "IFERROR(C1/H9,9) -> 9", "IFERROR(SQRT(C1),9) -> 1", "PERCENTILE(B1:B5,0.5*C1) -> 30", "SUBTOTAL(9,B1:B5)*C1 -> 150",
            "IFERROR(CORREL(H1:H3,A1:A3),9) -> 9", "IFERROR(SLOPE(A1:A3,H1:H3),9) -> 9", "IFERROR(SKEW(H1:H3),9) -> 9", "IFERROR(T.TEST({2;3;4},{1;2;3},2,1),9) -> 9", "IFERROR(F.TEST(H1:H3,A1:A3),9) -> 9",
            "IF(COVARIANCE.P(H1:H3,A1:A3)=0,1,2) -> 1", "IF(SLOPE(H1:H3,A1:A3)=0,1,2) -> 1", "IF(T.TEST(A1:A5,B1:B5,2,2)<0.05,1,2) -> 1", "SWITCH(27^(1/3),81^(1/4),1,2) -> 1", "SUBTOTAL(8^(1/3),B1:B5) -> 5",
            """IF(CONVERT(212,"F","C")>=99,1,2) -> 1""");
        // The constant of a line through the origin is next to nothing beside the data, and for use as it is.
        T.True(b.Eval("=LET(d,LINEST(B1:B5,B1:B5),INDEX(d,1,2))").IsNumber && b.Usable("Z100"), "INDEX of a line that has a name takes its second number whatever its last figures are");
    }

    static void Handed()
    {
        var b = Cells();
        b.W.DefineName("Root", "=27^(1/3)");
        b.W.DefineName("Slope", "=INDEX(LINEST(Sheet1!$B$1:$B$5,Sheet1!$B$1:$B$5),1,1)");
        b.W.DefineName("Third", "=LAMBDA(x,x^(1/3))");
        b.W.DefineName("Pick", "=LAMBDA(k,CHOOSE(k,11,12,13))");
        Ask(b, false,
            "OFFSET(A1,D1,0) -> 8", "OFFSET(A1,D2,0) -> 8", "OFFSET(A1,D3,0) -> 8", "OFFSET(A1,SUM(D1:D1),0) -> 8", "OFFSET(A1,MAX(C1:C2),0) -> 8", "OFFSET(A1,+D2,0) -> 8", "OFFSET(A1,VALUE(D2&\"\")*D1,0) -> 8",
            "CHOOSE(Root,11,12,13) -> 13", "OFFSET(A1,Slope,0) -> 8", "Pick(Third(27)) -> 13", "Pick(Root) -> 13", "LET(k,Root,CHOOSE(k,11,12,13)) -> 13", "LET(k,1,m,Third(8)*k,CHOOSE(m,11,12,13)) -> 12",
            "LET(f,LAMBDA(x,CHOOSE(x,11,12,13)),f(27^(1/3))) -> 13", "SUM(MAP({8,27},LAMBDA(x,CHOOSE(x^(1/3),11,12,13)))) -> 25", "REDUCE(0,{8,27},LAMBDA(a,x,a+CHOOSE(x^(1/3),11,12,13))) -> 25",
            "SUM(BYROW(K1:K1,LAMBDA(r,CHOOSE(SUM(r)^(1/3),11,12,13)))) -> 13", "SUM(CHOOSE({1,2,3}^1*8^(1/3)/2,11,12,13)) -> 36", "SUMPRODUCT(--(K1:K1^(1/3)-3=0)) -> 1",
            "LET(x,27^(1/3),y,81^(1/4),IF(x-y=0,1,2)) -> 1");
        Ask(b, true,
            "CHOOSE(ROUND(Root,9),11,12,13) -> 13", "Pick(ROUND(Third(27),6)) -> 13", "LET(k,Root,k*2) -> 6", "LET(k,Root,j,Root,IF(k=j,1,2)) -> 1", "LET(k,Root,IF(k-Root=0,1,2)) -> 1",
            "SUM(MAP({8,27},LAMBDA(x,x^(1/3)))) -> 5", "REDUCE(0,{1,2},LAMBDA(a,x,a+CHOOSE(x,11,12,13))) -> 23", "LET(u,27^(1/3),IF(FALSE,CHOOSE(u,1,2,3),7)) -> 7", "LET(u,CHOOSE(27^(1/3),1,2,3),5) -> 5");
    }

    static void Readers()
    {
        var b = Cells();
        b.F("F1", "=OFFSET(A1,C1,0)").F("F2", "=F1+1").F("F3", "=IFERROR(F1,0)").F("F4", "=SUM(F1:F3)").F("F5", "=COUNT(F1)").F("F6", "=IF(TRUE,1,F1)").F("F7", "=ROW(F1)");
        // Two cells here, one in Excel; three here, four in Excel; the column beside.
        b.F("M1", "=OFFSET(A1,0,0,8^(1/3),1)").F("O1", "=OFFSET(A1,0,0,64^(1/3),1)").F("Q1", "=OFFSET(A1,0,0,1,8^(1/3))").F("M6", "=M2*1").F("O6", "=IF(O4=\"\",\"empty\",\"filled\")").F("Q6", "=COUNT(R1)");
        b.Calc();
        foreach (string cell in (string[])["F1", "F2", "F3", "F4", "M1", "M2", "O1", "O2", "O3", "Q1", "R1", "M6", "O6", "Q6"]) T.True(!b.Usable(cell), $"{cell} is for viewing only: {Book.Show(b.V(cell))}");
        foreach (string cell in (string[])["C1", "C2", "D1", "D3", "F7"]) T.True(b.Usable(cell), $"{cell} is for use: {Book.Show(b.V(cell))}");
        T.Same(b.S.GetSpillSize(0, 14) ?? default, (3, 1), "the cube root of 64 is 3.9999999999999996 here");
        var (row, col) = Book.At("O4");
        T.True(b.W.Calc.InRoom(b.S, row, col), "the fourth cell, which Excel fills, is no missing value");
        // What is chosen between arrays decides how many cells are filled.
        b.F("T1", "=IF(SUM(J1:J3)-1=0,A1:A2,A1:A3)").Calc();
        (row, col) = Book.At("T3");
        T.True(!b.Usable("T1") && b.W.Calc.InRoom(b.S, row, col), "a third cell that Excel fills");
        // A cell that shows an error where Excel may have a number, and one that shows it whatever the last figures are.
        b.F("G1", "=1/(C1-1)").F("G2", "=IFERROR(G1,0)").F("G3", "=COUNT(G1)").F("G4", "=C1/H9").F("G5", "=IFERROR(G4,0)").F("G6", "=COUNT(G4)").Calc();
        foreach (string cell in (string[])["G2", "G3"]) T.True(!b.Usable(cell), $"{cell} is for viewing only: {Book.Show(b.V(cell))}");
        foreach (string cell in (string[])["G5", "G6"]) T.True(b.Usable(cell), $"{cell} is for use: {Book.Show(b.V(cell))}");
        // The choice rounded: all of it is for use at once, and again in doubt.
        b.F("F1", "=OFFSET(A1,ROUND(C1,8),0)").Calc();
        foreach (string cell in (string[])["F1", "F2", "F3", "F4"]) T.True(b.Usable(cell), $"{cell} is for use once the number is rounded");
        b.F("F1", "=OFFSET(A1,C1,0)").Calc();
        T.True(!b.Usable("F1") && !b.Usable("F4"), "and not without that");
    }

    // Adjacent observations can be closer than the arithmetic tolerance. Changing observations
    // matters even when they are equal and a subsequent subtraction reveals no difference yet.
    static void CloseNeighbours()
    {
        const double first = 999999999999998, second = first + 1;
        foreach (string fit in (string[])["INDEX(LINEST(B1:B5,B1:B5),1,1)", "SUM(0.7,0.2,0.1)"])
        {
            var b = Cells();
            var read = b.W.AddSheet("Read");
            b.Set("A1", first).Set("A2", second).Set("A3", first).Set("G1", 45000.4).Set("G2", 45000.4000004)
                .F("C1", "=" + fit).F("D1", "=OFFSET(G1,C1,0)").F("E1", "=(D1-G1)*86400").F("F1", "=(OFFSET(G1,C1,0)-G1)*86400")
                .F("H1", "=OFFSET(A1,C1,0)").F("I1", "=H1-A1").F("H2", "=ROUND((D1-G1)*86400,3)")
                .F("M1", "=OFFSET(A1,C1,0,2,1)").F("N1", "=M2-A2")
                .F("O1", "=OFFSET(G1,ROUND(C1,8),0)").F("P1", "=(O1-G1)*86400")
                .F("A1", "=IFERROR(N(Sheet1!D1),-7)", read).F("B1", "=(A1-Sheet1!G1)*86400", read)
                .F("C1", "=IFERROR(N(Sheet1!M2),-7)", read).F("D1", "=IFERROR(N(Sheet1!I1),-7)", read);

            void Held()
            {
                b.Calc();
                foreach (string cell in (string[])["D1", "E1", "F1", "H1", "H2", "I1", "M1", "M2", "N1"])
                    T.True(!b.Usable(cell), $"{fit}, {cell} still usable");
                foreach (string cell in (string[])["A1", "B1", "C1", "D1"])
                    T.True(!b.Usable(cell, read), $"{fit}, Read!{cell} still usable");
                T.True(b.Usable("C1") && b.V("C1").Number == 1 && b.Usable("P1"), fit + " and rounding before the choice stay usable");
                T.Same(b.V("P1").Number, (b.V("G2").Number - b.V("G1").Number) * 86400, "direct timestamp difference");
            }
            Held();
            T.Same(b.V("I1").Number, 1.0, "worksheet subtraction");
            T.Same(b.V("F1").Number, b.V("P1").Number, "worksheet inline timestamp");
            b.Set("A2", first).Set("G2", 45000.4); Held();
            b.Set("A2", second).Set("G2", 45000.4000004).Set("B1", 15); Held();
            b.Set("B1", 10); Held();
            b.F("C1", "=ROUND(" + fit + ",8)").Calc();
            T.True(b.Usable("M2") && b.Usable("F1") && b.Usable("D1", read), "early rounding recovered the child and both readers");
        }

        var choices = Cells().Set("A1", first).Set("A2", second).Set("A3", second)
            .Set("G1", 45000.4).Set("G2", 45000.4000004).Set("G3", 45000.4000006).Set("H1", 45000.4000004).Set("H2", 45000.4);
        Ask(choices, false,
            "CHOOSE(8^(1/3),A1,A2)-A1 -> 1",
            "INDEX(A1:A2,CHOOSE(8^(1/3),1,2))-A1 -> 1",
            "XLOOKUP(CHOOSE(8^(1/3),1,2),{1;2},A1:A2)-A1 -> 1",
            "INDEX(CHOOSEROWS(G1:G2,8^(1/3)),1,1) -> 45000.4000004",
            "INDEX(CHOOSECOLS(G1:H1,8^(1/3)),1,1) -> 45000.4000004",
            "INDIRECT(CHOOSE(8^(1/3),\"A1\",\"A2\")) -> 999999999999999",
            "VLOOKUP(CHOOSE(8^(1/3),10,20),B1:G2,6,FALSE) -> 45000.4000004",
            "INDEX(VLOOKUP(CHOOSE(8^(1/3),10,20),B1:H2,{6,7},FALSE),1,1) -> 45000.4000004",
            "INDEX(FILTER(G1:G2,{1;2}=CHOOSE(8^(1/3),1,2)),1,1) -> 45000.4000004",
            "SMALL(G1:G3,8^(1/3)) -> 45000.4000004",
            "AGGREGATE(15,6,G1:G3,8^(1/3)) -> 45000.4000004",
            "LARGE(G1:G3,2+(1-SUM(0.7,0.2,0.1))*8) -> 45000.4000004",
            "AGGREGATE(14,6,G1:G3,2+(1-SUM(0.7,0.2,0.1))*8) -> 45000.4000004",
            "OFFSET(A2,C1,0) -> 999999999999999",
            "CHOOSE(8^(1/3),A2,A3) -> 999999999999999",
            "OFFSET(A1,C1,0)-OFFSET(A1,C1,0) -> 0",
            "INDEX(TAKE(A1:A2,8^(1/3)),1,1) -> 999999999999998");
        Ask(choices, true, "CHOOSE(ROUND(8^(1/3),8),A1,A2)-A1 -> 1",
            "OFFSET(A2,ROUND(C1,8),0) -> 999999999999999", "INDEX(A1:A2,2)-A1 -> 1",
            "VLOOKUP(20,B1:G2,6,FALSE) -> 45000.4000004",
            "SMALL(G1:G3,ROUND(8^(1/3),8)) -> 45000.4000004",
            "AGGREGATE(14,6,G1:G3,ROUND(8^(1/3),8)) -> 45000.4000004");

        // Each of the five stored near-ties can reverse the order of distinct observations.
        for (int i = 1; i <= 5; i++) choices.Set($"K{i}", 10 * i);
        foreach (string near in (string[])["8^(1/3)", "SUM(0.6,0.7,0.7)", "LOG(100,10)", "2*SUM(J1:J3)", "INDEX(LINEST(K1:K5,K1:K5),1,1)*2"])
        {
            choices.F("S1", $"=SORT(VSTACK(2,{near}))").F("T1", "=IFERROR(N(S2),0)").Calc();
            T.True(choices.V("S1").Number == 2 && choices.V("S2").Number == 2 && !choices.Usable("S1") && !choices.Usable("S2") && !choices.Usable("T1"), near);
        }
        choices.F("S1", "=SORT(VSTACK(2,ROUND(8^(1/3),8)))").Calc();
        T.True(choices.Usable("S1") && choices.Usable("S2") && choices.Usable("T1"), "rounding before sorting restores usability");

        // The obsolete value and the other observation agree exactly. Taking local results
        // resolves the former, but the uncertain choice must still be refused.
        var file = new Book();
        var raw = file.W.AddSheet("Raw");
        var reader = file.W.AddSheet("Read");
        file.W.BeginLoad();
        for (int i = 1; i <= 5; i++) file.Set($"B{i}", 10 * i);
        Value same = Value.Num(45000.4);
        file.Saved("A1", "=40000.4", same, sheet: raw).Set("A2", same.Number, raw).Set("F1", same.Number, raw)
            .Saved("C1", "=INDEX(LINEST(B1:B5,B1:B5),1,1)", Value.Num(1))
            .Saved("D1", "=OFFSET(Raw!A1,C1,0)", same)
            .Saved("E1", "=COUNT(D1)", Value.Num(1))
            .Saved("F1", "=COUNT(OFFSET(Raw!A1,C1,0))", Value.Num(1))
            .Saved("G1", "=COUNTA(CHOOSE(8^(1/3),Raw!A1,Raw!A2))", Value.Num(1))
            .Saved("A1", "=IFERROR(N(Sheet1!D1),-803)", same, sheet: reader)
            .Saved("B1", "=(A1-Raw!F1)*86400", Value.Num(0), sheet: reader);
        file.W.EndLoad();
        file.W.VerifySaved();
        for (int i = 0; i < 3; i++)
        {
            T.True(file.Usable("A1", raw) == (i > 0), "only the obsolete value is released");
            T.True(!file.Usable("D1") && !file.Usable("A1", reader) && !file.Usable("B1", reader), "equal saved observations, including readers");
            T.True(!file.Usable("E1") && !file.Usable("F1") && !file.Usable("G1"), "a count does not clear an uncertain selection");
            file.W.ReleaseHolds(); file.Calc();
        }
    }

    static void ThereAndBack()
    {
        var b = Cells();
        b.F("F1", "=OFFSET(A1,C1,0)").F("G1", "=SUM(OFFSET(A1,0,0,C1+1,1))").F("H1", "=IFERROR(N(F1),0)").F("I1", "=SUM(OFFSET(A1,0,0,1,C1+1))");
        void Held(string when)
        {
            b.Calc();
            foreach (string cell in (string[])["F1", "G1", "H1", "I1"]) T.True(!b.Usable(cell), $"{cell} {when}: {Book.Show(b.V(cell))}");
            T.True(b.Usable("C1") && b.Usable("C2") && Math.Abs(b.V("C1").Number - 1) < 1e-15 && b.V("C2").Number == 1, $"the slope {when}");
        }
        Held("at first");
        b.Set("B1", 15); Held("with 15 in B1");
        b.Set("B1", 10); Held("with 10 again");
        b.W.InsertRows(b.S, 0, 2); b.Calc();
        T.True(!b.Usable("F3") && !b.Usable("H3") && b.Usable("C3"), "two rows further down");
        b.W.DeleteRows(b.S, 0, 2); Held("and up again");
        b.W.RenameSheet(b.S, "Data"); Held("on a worksheet of another name");
        // A slope that is no whole number chooses the same cell in Excel, and so is for use.
        b.Set("B1", 10).F("C1", "=INDEX(LINEST(A1:A5,B1:B5),1,1)").Calc();
        T.True(b.Usable("F1") && b.Usable("H1"), $"a slope of {Book.Show(b.V("C1"))}");
    }

    static void FromFiles()
    {
        // Excel's own result (3), and the one of here (8), from a file: neither makes the choice one for use, and accepting StatsDirect's results does not.
        foreach (double saved in (double[])[3, 8])
        {
            var b = new Book();
            b.W.BeginLoad();
            double[] a = [3, 8, 1, 9, 2, 5, 6, 4, 7];
            for (int i = 0; i < 9; i++) b.S.SetNumber(i, 0, a[i]);
            for (int i = 0; i < 5; i++) b.S.SetNumber(i, 1, 10 * (i + 1));
            b.Saved("C1", "=INDEX(LINEST(B1:B5,B1:B5),1,1)", Value.Num(0.99999999999999989)).Saved("F1", "=OFFSET(A1,C1,0)", Value.Num(saved)).Saved("F2", "=F1+1", Value.Num(saved + 1))
                .Saved("F3", "=IFERROR(N(F1),0)", Value.Num(saved)).Saved("F4", "=OFFSET(A1,ROUND(C1,8),0)", Value.Num(8)).Saved("F5", "=CHOOSE(8^(1/3),11,12)", Value.Num(saved == 3 ? 11 : 12));
            b.W.EndLoad();
            b.W.VerifySaved();
            void Held(string when)
            {
                foreach (string cell in (string[])["F1", "F2", "F3", "F5"]) T.True(!b.Usable(cell), $"{cell} with {saved} in the file, {when}: {Book.Show(b.V(cell))}");
                T.True(b.Usable("C1") && b.Usable("F4"), $"the slope and what is rounded, {when}");
            }
            Held("as opened");
            b.W.ReleaseHolds(); b.Calc();
            Held("after StatsDirect's results were taken");
            b.Set("A9", 70).Calc();
            Held("after an edit elsewhere");
            b.Set("B1", 15).Calc(); Held("with 15 in B1");
            b.Set("B1", 10).Calc(); Held("with 10 again");
        }
    }

    static void CombinedMasks()
    {
        // Last figures can change both masks together. In desktop Excel for Mac, D2
        // and D4 both exceeded D1, giving 1 in E1 rather than the 0 here.
        var b = new Book();
        double[][] triples = [[6.4, 5.4, 8.4], [7.7, 8.7, 5.7], [5.7, 3.7, 6.7], [5.7, 8.7, 7.7]];
        for (int i = 1; i <= 4; i++)
        {
            for (int j = 0; j < 3; j++) b.S.SetNumber(i - 1, j, triples[i - 1][j]);
            b.F($"D{i}", $"=STDEV.S(A{i}:C{i})");
        }
        b.F("E1", "=SUMPRODUCT((D1:D2>D1)*(D3:D4>D1))")
            .F("E2", "=IFERROR(N(E1),999)")
            .F("E3", "=SUMPRODUCT((D1:D2>D1)*(D3:D4>D1)*B1:B2)")
            .F("E4", "=SUMPRODUCT(--(D1:D2>D1),--(D3:D4>D1))")
            .F("E5", "=SUM(IF((D1:D2>D1)*(D3:D4>D1),1,0))")
            .F("E6", "=LET(x,D1:D2>D1,y,D3:D4>D1,SUMPRODUCT(x*y))")
            .F("E7", "=SUMPRODUCT((D1:D2>1)*(D3:D4<2))");
        // Repeat the two comparisons on long columns, also using equality and
        // reversed inequalities. The rows after the first two are never close.
        b.F("G1", "=D1").F("G2", "=D2").F("H1", "=D3").F("H2", "=D4");
        for (int i = 3; i <= 65; i++) b.Set($"G{i}", 0).Set($"H{i}", 0);
        string[] ops = [">", ">=", "<", "<=", "=", "<>"];
        for (int i = 0; i < ops.Length; i++)
            b.F($"J{i + 1}", $"=SUMPRODUCT((G1:G65{ops[i]}D1)*(H1:H65{ops[i]}D1))");
        int[] rounded = [0, 2, 63, 65, 2, 63];
        foreach (bool round in new[] { false, true, false })
        {
            for (int i = 1; i <= 4; i++)
                b.F($"D{i}", round ? $"=ROUND(STDEV.S(A{i}:C{i}),8)" : $"=STDEV.S(A{i}:C{i})");
            b.Calc();
            for (int i = 1; i <= 6; i++)
            {
                T.True(b.V($"E{i}").IsNumber && b.V($"E{i}").Number == 0 && b.Usable($"E{i}") == round, $"E{i}, rounded {round}");
                T.True(b.V($"J{i}").IsNumber && b.V($"J{i}").Number == rounded[i - 1] && b.Usable($"J{i}") == round, $"J{i}, rounded {round}");
            }
            T.True(b.Usable("E7") && b.V("E7").Number == 2, "unambiguous masks");
        }
    }

    static void ProductTests()
    {
        // One more than a multiple of 64: check both whole groups and the last observation.
        var b = new Book();
        const int n = 65;
        for (int i = 1; i <= n; i++)
            b.Set($"A{i}", i).Set($"B{i}", i - 24).Set($"C{i}", i % 5);
        b.Set("D1", Math.BitIncrement(31d));
        string[] tests = [">", ">=", "<", "<=", "=", "<>"];
        for (int j = 1; j <= tests.Length; j++)
        {
            string test = $"(A1:A65{tests[j - 1]}D1)";
            b.F($"E{j}", $"=SUMPRODUCT({test}*B1:B65)")
                .F($"F{j}", $"=SUMPRODUCT({test}*(C1:C65<2))")
                .F($"G{j}", $"=SUM(IF({test},B1:B65,0))");
        }
        foreach (int last in new[] { 65, 31, 65 })
        {
            b.Set("A65", last).Calc();
            for (int j = 1; j <= tests.Length; j++)
            {
                int total = 0, count = 0;
                for (int i = 1; i <= n; i++)
                {
                    int x = i == n ? last : i;
                    bool yes = j switch { 1 => x > 31, 2 => x >= 31, 3 => x < 31, 4 => x <= 31, 5 => x == 31, _ => x != 31 };
                    if (yes) { total += i - 24; if (i % 5 < 2) count++; }
                }
                foreach (char c in "EFG")
                {
                    string cell = $"{c}{j}";
                    T.True(b.Usable(cell) && b.V(cell).IsNumber && b.V(cell).Number == (c == 'F' ? count : total), $"{cell} with last value {last}");
                }
            }
        }
        // An error in an unselected row survives multiplication by zero, but IF selects only its other arm.
        b.F("B1", "=1/0").Calc();
        T.True(b.V("E1").Error == ErrorCode.Div0 && b.Usable("G1") && b.V("G1").IsNumber, "unselected error");
        // Equal standard deviations from distinct source observations. The final row may
        // be included or excluded if the least significant figures change.
        b.Set("B1", -23).Set("J1", 26.6).Set("K1", 36.9).Set("L1", 2.3)
            .Set("J2", 37).Set("K2", 12.7).Set("L2", 2.4)
            .F("A65", "=STDEV.S(J2:L2)").F("D1", "=STDEV.S(J1:L1)").F("H1", "=IFERROR(E1,0)").Calc();
        foreach (string at in (string[])["E1", "F1", "G1", "H1"]) T.True(!b.Usable(at), $"{at} at calculated tie");
        b.F("D1", "=ROUND(STDEV.S(J1:L1),8)").Calc();
        foreach (string at in (string[])["E1", "F1", "G1", "H1"]) T.True(b.Usable(at), $"{at} after rounding");
    }

    // The order of these calculated inputs can turn on a last figure. An edit breaks one tie and makes another.
    static void ChangedTies()
    {
        // These different measurements can give the same stored SD. With
        // enough other observations the sampled shifts used to move them as
        // one, admitting a wrong rank or an extra row of a masked sum.
        var tied = new Book();
        double[][] samples = [[.8, 5.8, 5.4], [6.1, 6.5, 1.5], [2, 2.4, 7], [8.2, .5, 3.5], [.5, 8.2, 5.2]];
        for (int i = 1; i <= 80; i++)
        {
            double[] row = i <= 5 ? samples[i - 1] : [i, i * 3, 11];
            for (int c = 0; c < 3; c++) tied.S.SetNumber(i - 1, c, row[c]);
            tied.F($"D{i}", $"=STDEV.S(A{i}:C{i})").F($"E{i}", $"=ROUND(D{i},8)");
        }
        tied.F("G1", "=RANK.AVG(D2,D1:D80)").F("G2", "=SUMPRODUCT((D1:D80>=D5)*(C1:C80<5))")
            .F("G3", "=SUM(IF(D1:D80>=D5,B1:B80,0))").F("G4", "=IFERROR(N(G2),-77)")
            .F("H1", "=RANK.AVG(E2,E1:E80)").F("H2", "=SUMPRODUCT((E1:E80>=E5)*(C1:C80<5))");
        foreach (double x in new[] { .5, 50, .5 })
        {
            tied.Set("A5", x).Calc();
            T.True(!tied.Usable("G1") && tied.Usable("H1") && tied.Usable("H2"), "different sources and rounded ties");
            foreach (string cell in new[] { "G2", "G3", "G4" })
                T.True(tied.Usable(cell) == (x > 1), $"tied mask and reader at {cell} with A5={x}");
        }

        var b = new Book();
        double[][] data = [[1, 2, 3], [3, 2, 1], [1, 4, 2], [2, 1, 4], [3, 4, 7], [8, 10, 5]];
        for (int i = 1; i <= data.Length; i++)
        {
            for (int c = 0; c < 3; c++) b.S.SetNumber(i - 1, c, data[i - 1][c]);
            b.F($"D{i}", $"=STDEV.S(A{i}:C{i})").F($"E{i}", $"=RANK.AVG(D{i},D$1:D$6)").F($"F{i}", $"=PERCENTRANK(D$1:D$6,D{i})")
                .F($"G{i}", $"=IFERROR(E{i}+1,999)").F($"H{i}", $"=IFERROR(F{i}*10,999)");
        }
        foreach (int first in new[] {1, 6, 1})
        {
            b.Set("A1", first).Calc();
            double[] ranks = first == 1 ? [5.5, 5.5, 3.5, 3.5, 2, 1] : [2.5, 6, 4.5, 4.5, 2.5, 1];
            double[] places = first == 1 ? [0, 0, 0.4, 0.4, 0.8, 1] : [0.6, 0, 0.2, 0.2, 0.6, 1];
            for (int i = 1; i <= data.Length; i++)
            {
                T.True(b.Usable($"D{i}") && b.V($"E{i}").Number == ranks[i - 1] && b.V($"F{i}").Number == places[i - 1], $"ranks in row {i} with A1={first}");
                bool clear = i == 6 || i == (first == 1 ? 5 : 2);
                foreach (char c in "EFGH") T.True(b.Usable($"{c}{i}") == clear, $"{c}{i} with A1={first}");
            }
        }
    }

    // Excel for Windows: the first SD can take the next higher cut (0.1, or 0.001).
    // Moving groups of calculated numbers together need not put it on both sides.
    static void PercentRankTies()
    {
        // The last figure of a distant SD has no bearing on two identical inputs.
        var exact = new Book();
        exact.Set("A1", 1).Set("A2", 1).F("A3", "=STDEV.S(6,7.3,87)").F("B1", "=PERCENTRANK.INC(A1:A3,A1)").Calc();
        T.True(exact.Usable("B1") && exact.V("B1").Number == 0, "unchanged exact tie");

        foreach (int n in (int[])[21, 41, 4001])
        {
            var b = new Book();
            double[][] rows = [[1.2, 8.5, 1.5], [7.9, .6, .9], [1.1, 8.4, 1.4], [8, 7.7, .7], [1.3, 8.6, 8.3], [.4, .7, 7.7]];
            int tied = n == 21 ? 3 : 6, places = n == 4001 ? 3 : 1;
            for (int i = 1; i <= n; i++)
            {
                double[] values = i <= tied ? rows[i - 1] : [0, 20 + i, 35 + i];
                for (int c = 0; c < 3; c++) b.S.SetNumber(i - 1, c, values[c]);
                b.F($"D{i}", $"=STDEV.S(A{i}:C{i})").F($"F{i}", $"=ROUND(D{i},4)");
            }
            foreach (string name in (string[])["PERCENTRANK", "PERCENTRANK.INC", "PERCENTRANK.EXC"])
            {
                string call = $"{name}(D1:D{n},D1,{places})";
                b.F("E1", "=" + call).F("E2", "=IFERROR(N(E1),-77)").F("E3", $"=IFERROR(N({call}),-77)");
                b.F("E4", $"={name}(D1:D{n},D7,{places})").F("E5", $"={name}(F1:F{n},F1,{places})");
                if (n == 4001) b.F("E6", $"={name}(D1:D{n},D1,1)");
                foreach (double first in (double[])[1.2, 30, 1.2])
                {
                    b.Set("A1", first).Calc();
                    foreach (string cell in (string[])["E1", "E2", "E3"])
                        T.True(b.Usable(cell) == (first == 30), $"{cell} of {call} with A1={first}");
                    T.True(b.Usable("D1") && b.Usable("E4") && b.Usable("E5") && (n != 4001 || b.Usable("E6")), $"unambiguous results of {call} with A1={first}");
                }
            }
        }
    }

    static void OneExtremeRange()
    {
        // Reusing the last sort must never lend it to a different range, even
        // if both have the same length and only the cutoff has changed.
        try
        {
            RangeCache.KeepAlways(true);
            var b = new Book();
            for (int i = 1; i <= 321; i++) b.Set($"A{i}", i).Set($"B{i}", i);
            b.F("D1", "=MAXIFS(B1:B320,A1:A320,\"<=\"&C1)");
            b.F("E1", "=MAXIFS(B1:B320,A2:A321,\"<=\"&C1)");
            b.F("F1", "=IFERROR(D1-E1,-1)");
            foreach (int cutoff in new[] { 78, 2, 300, 78 })
            {
                b.Set("C1", cutoff).Calc();
                T.True(b.Usable("D1") && b.V("D1").Number == cutoff, "original order");
                T.True(b.Usable("E1") && b.V("E1").Number == cutoff - 1, "shifted order");
                T.True(b.Usable("F1") && b.V("F1").Number == 1, "dependent");
                var cache = b.W.Calc.Cache;
                for (int offset = 0; offset <= 1; offset++)
                {
                    var stats = cache.Get(new RangeArea(b.S, offset, 0, offset + 319, 0));
                    long before = cache.HeldNow;
                    int low = cutoff - offset - 1;
                    T.True(stats.Position(cutoff, 0.25) == (low, low + 1), "both sides of a tie");
                    T.True(cache.HeldNow == before, "checking for a tie allocated a second sorted column");
                }
            }
            b.F("G1", "=MEDIAN(A1:A320)").Set("A320", 1).Calc();
            T.True(b.V("G1").Number == 159.5 && b.V("D1").Number == 320 && b.V("E1").Number == 319, "changed order");
            b.Set("A320", 320).Set("B1", 999).Calc();
            T.True(b.V("G1").Number == 160.5 && b.V("D1").Number == 999 && b.V("E1").Number == 999, "changed winner");
        }
        finally { RangeCache.KeepAlways(false); }
    }

    static void ShortRowKeys()
    {
        // Compare a single horizontal reference with explicit arguments on
        // either side of the short-row cutoff and at large common offsets.
        var b = new Book();
        for (int n = 2; n <= 17; n++)
        {
            var refs = new List<string>();
            for (int c = 0; c < n; c++)
            {
                string cell = $"{(char)('A' + c)}{n}";
                refs.Add(cell);
                b.Set(cell, 1e12 + (c * 37 % 41));
            }
            b.F($"R{n}", $"=STDEV.S(A{n}:{refs[^1]})");
            b.F($"S{n}", $"=STDEV.S({string.Join(",", refs)})");
        }
        b.F("T2", "=IFERROR(R2,42)").Calc();
        for (int n = 2; n <= 17; n++)
            T.True(Shown(b, n - 1, 17) == Shown(b, n - 1, 18) && b.Usable($"R{n}"), $"row width {n}");
        b.Set("B2", Math.BitIncrement(1e12)).Calc();
        double sd = (Math.BitIncrement(1e12) - 1e12) / Math.Sqrt(2);
        T.True(Math.Abs(b.V("R2").Number - sd) < 1e-19 && b.Usable("T2"), "adjacent measurements");
        b.Set("B2", "missing").Calc();
        T.True(b.V("R2").IsError && b.V("T2").Number == 42, "one observation");
        b.Set("B2", 1e12 + 2).Calc();
        T.True(b.Usable("T2") && b.V("T2").Number == Math.Sqrt(2), "numeric again");
        var held = new Book();
        held.W.BeginLoad();
        held.Set("A2", 1).Saved("B2", "=A2+1", Value.Num(2), held: true);
        held.F("R2", "=STDEV.S(A2:B2)").F("T2", "=IFERROR(R2,42)");
        held.W.EndLoad();
        held.W.VerifySaved();
        held.Set("A2", 4).Calc();
        T.True(!held.Usable("R2") && !held.Usable("T2"), "a held observation or its reader was released");
    }

    static void CloseWinners()
    {
        // These tests separate different choices of observation from
        // slightly different values of the same measurement.
        var b = new Book();
        b.Set("A1", -1).F("A2", "=(2-8^(1/3))*1").Set("B1", 1).Set("B2", 1.00000000000001);
        b.F("F2", "=MAXIFS(B1:B2,A1:A2,\"<=0\")").F("F3", "=AVERAGEIF(A1:A2,\"<=0\",B1:B2)");
        b.F("G2", "=(F2-1)*1E14").F("G3", "=IFERROR((F3-1)*1E14,0)");
        b.F("H2", "=(MAXIFS(B1:B2,A1:A2,\"<=0\")-1)*1E14").F("H3", "=(AVERAGEIF(A1:A2,\"<=0\",B1:B2)-1)*1E14");
        b.F("I2", "=MAXIFS(B1:B2,A1:A2,\"<=0.001\")").F("I3", "=AVERAGEIF(A1:A2,\"<=0.001\",B1:B2)").Calc();
        foreach (string cell in new[] { "F2", "F3", "G2", "G3", "H2", "H3" })
            T.True(!b.Usable(cell), $"selection can change at {cell}");
        T.True(b.Usable("I2") && b.Usable("I3"), "fixed selection");
        b.Set("A2", -1).Calc();
        T.True(b.Usable("G2") && b.Usable("G3") && b.V("G2").Number > 0.9, "settled selection");

        var c = new Book();
        c.F("A1", "=0.7*(1-5/1E15)").Set("A2", 0.7).F("B1", "=\"<=\"&A1");
        c.F("C1", "=COUNTIF(A1:A2,B1)").F("D1", "=IFERROR(C1,0)").Calc();
        T.True(!c.Usable("B1") && !c.Usable("C1") && !c.Usable("D1"), "product used as a threshold");
        c.Set("A1", 0.65).Calc();
        T.True(c.Usable("D1") && c.V("D1").Number == 1, "ordinary product threshold");
    }

    static void ProductArrays()
    {
        // A possible extra rounding step in one product changes the first
        // criterion at 15 figures. Keep numeric cells, check the selection.
        var b = new Book();
        b.Set("A1", 1).Set("A2", 0.7).Set("B1", 1).F("B2", "=1-5/1E15");
        b.F("C1", "=A1:A2*B1:B2").F("D1", "=COUNTIF(C1:C2,\"<=0.699999999999996\")");
        b.F("D2", "=IFERROR(D1,-1)").F("D3", "=C2<=0.699999999999996");
        b.F("E1", "=A1:A2*B2").F("F1", "=COUNTIF(E1:E2,\"<=0.699999999999996\")");
        b.F("G1", "=A1:A2*{1,0.999999999999995}").F("I1", "=H2<=0.699999999999996");
        b.F("I2", "=COUNTIF(C1:C2,\"<=0.8\")");
        b.Calc();
        foreach (string cell in new[] { "C1", "C2", "E1", "E2", "G1", "G2", "H1", "H2" })
            T.True(b.Usable(cell) && b.V(cell).IsNumber, $"numeric product {cell}");
        foreach (string cell in new[] { "D1", "D2", "D3", "F1", "I1" })
            T.True(!b.Usable(cell), $"uncertain product decision {cell}");
        T.True(b.Usable("I2") && b.V("I2").Number == 1, "stable product selection");
        b.Set("A2", 0.6).Calc();
        T.True(b.Usable("D2") && b.V("D2").Number == 1 && b.Usable("I1"), "product after edit");
        // Centring the entire sample precedes any rounding in the product.
        var centred = new Book();
        var rng = new Random(134);
        for (int i = 1; i <= 3000; i++)
            centred.Set($"A{i}", rng.Next(400,1200) / 10.0).Set($"B{i}", rng.Next(140,211) / 100.0);
        centred.F("C1", "=(A1:A3000-AVERAGE(A1:A3000))*B1:B3000").Calc();
        for (int i = 1; i <= 3000; i++)
            T.True(centred.Usable($"C{i}"), $"centred product {i}");
        var a = new Book();
        for (int i = 0; i < 3000; i++)
            a.Set($"A{i+1}", (410 + (i * 811 + 101) % 940) / 10.0).Set($"B{i+1}", (140 + (i * 37 + 7) % 61) / 100.0);
        a.F("C1", "=0.007184*A1:A3000^0.425*(100*B1:B3000)^0.725").F("D1", "=A1:A3000/B1:B3000^2*1.3").Calc();
        for (int i = 1; i <= 3000; i++)
            T.True(a.Usable($"C{i}") && a.Usable($"D{i}") && a.V($"C{i}").Number > 0 && a.V($"D{i}").Number > 0, $"numeric spill {i}");
    }

    static void CancellingProducts()
    {
        // Excel for Windows and Excel for Mac disagree on the individual
        // products by one step. Adding unlike signs exposes that step.
        string[] terms = [
            "SUM(C1:C2)", "SUMPRODUCT(A1:A2,B1:B2)", "SUMPRODUCT(A1:A2*B1:B2)",
            "(C1+C2)", "AVERAGE(C1:C2)", "SUM(C1,C2)", "SUM(C1#)",
            "SUM(A1:A2*B1:B2)", "AVERAGE(A1:A2*B1:B2)", "(A1*B1+A2*B2)",
            "MMULT(TRANSPOSE(A1:A2),B1:B2)", "INDEX(MMULT(TRANSPOSE(A1:A2),B1:B2),1,1)",
            "SUMPRODUCT(+A1:A2,B1:B2)", "SUMPRODUCT((B1:B2<>0)*1,A1:A2,B1:B2)",
            "SUMPRODUCT(C1:C2)", "SUMPRODUCT(A1:A2,B1:B2,{1;1})"
        ];
        foreach (bool large in new[] { false, true })
        {
            var b = new Book();
            var other = b.W.AddSheet("Read");
            void Inputs()
            {
                if (large) b.Set("A1", 166.03).Set("B1", 37.9).Set("A2", -6292.537);
                else b.Set("A1", 0.7).F("B1", "=1-5/1E15").Set("A2", -0.7);
                b.Set("B2", 1);
            }
            Inputs();
            b.F("C1", "=A1:A2*B1:B2");
            string scale = large ? "2^40" : "1E16";
            for (int i = 1; i <= terms.Length; i++)
            {
                b.F($"D{i}", "=" + terms[i-1]).F($"E{i}", $"={terms[i-1]}*{scale}")
                 .F($"F{i}", $"=D{i}*{scale}").F($"G{i}", $"=IF(E{i}=0,3,8)")
                 .F($"H{i}", $"=E{i}+SEQUENCE(1,2,0)")
                 .F($"A{i}", $"=IFERROR(N(Sheet1!F{i}),-7)", other)
                 .F($"B{i}", $"=SUM(Sheet1!H{i}:I{i})", other);
            }
            void Check(bool safe)
            {
                T.True(b.Usable("C1") && b.Usable("C2"), "raw products");
                for (int i = 1; i <= terms.Length; i++)
                {
                    foreach (var c in "DEFGHI") T.True(b.Usable($"{c}{i}") == safe, $"{large} {terms[i-1]} {c}{i} safe={safe}");
                    T.True(b.Usable($"A{i}", other) == safe && b.Usable($"B{i}", other) == safe, "linked readers");
                    if (safe) T.True(b.V($"D{i}").Number == (terms[i-1].StartsWith("AVERAGE") ? 0.125 : 0.25), "stable total");
                }
            }
            b.Calc();
            Check(false);
            b.W.VerifySaved();
            b.W.ReleaseHolds();
            Check(false);
            b.Set("B2", 0.25).F("K1", $"=D1:D2*{scale}").F("L1", $"=VSTACK(0,D1*{scale})")
             .F("C1", "=IFERROR(N(Sheet1!L2),-7)", other).Calc();
            T.True(!b.Usable("K1") && !b.Usable("L2") && !b.Usable("C1", other), "scaled whole numbers in spills");
            T.True(b.Usable("D1") && !b.Usable("E1") && !b.Usable("F1"), "different whole numbers after scaling");
            b.Set("A1", 0.75).Set("A2", -0.5).Set("B1", 1).Set("B2", 1).Calc();
            Check(true);
            T.True(b.Usable("K1") && b.Usable("L2") && b.Usable("C1", other), "stable scaled spill");
            Inputs();
            b.Calc();
            Check(false);
        }
    }


    static void SignedRankZero()
    {
        // With differences 0,1,2,3,4,5 the two-sided signed-rank P is 2/32.
        // Counting one binary step as a positive observation would give 2/64.
        double step = Math.ScaleB(1, -33);
        foreach (double cache in new[] { step, 901.0 })
        {
            var b = new Book();
            var reader = b.W.AddSheet("Readers");
            b.W.AgreementCountsAsChecked = true;
            b.W.BeginLoad();
            b.Set("A1", 300000.2).Set("B1", 300000.4).Set("C1", 600000.6);
            b.Set("A2", 1).Set("B2", 0).Set("C2", 0).Set("A3", step);
            b.Saved("D1", "=(A1+B1-C1)", Value.Num(cache))
             .F("E1", "=IFERROR(D1,0)").F("F1", "=(A1+B1-C1)*1")
             .F("G1", "=ROUND(A1+B1-C1,10)").F("H1", "=IFERROR((A1+B1-C1),0)")
             .F("I1", "=A1+B1-C1").F("J1", "=ROUND(A1+B1-C1,1)")
             .F("K1", "=(A1:A2+B1:B2-C1:C2)").F("L1", "=ROUND(A1:A2+B1:B2-C1:C2,9)")
             .F("M1", "=A3").F("N1", "=(C1-(A1+B1))")
             .F("O1", "=(A1+B1+(-C1))").F("P1", "=IFERROR(N(Sheet1!D1),0)", reader);
            b.W.EndLoad();
            b.W.VerifySaved();
            Check(false);
            b.W.ReleaseHolds();
            b.Calc();
            Check(false);
            T.True(b.V("D1").Number == step && b.V("N1").Number == -step, "plain differences kept for display");
            T.True(b.V("I1").Number == 0 && b.V("J1").Number == 0 && b.V("L1").Number == 0, "zeros");
            b.Set("C1", 600000.5).Calc();
            Check(true);
            b.Set("C1", 600000.6).Calc();
            Check(false);
            void Check(bool changed)
            {
                foreach (string address in new[] { "D1", "E1", "F1", "G1", "H1", "K1", "K2", "N1", "O1" })
                    T.True(b.Usable(address) == changed, $"signed-rank {address}, changed {changed}");
                T.True(b.Usable("P1", reader) == changed, "linked signed-rank difference");
                foreach (string address in new[] { "A3", "I1", "J1", "L1", "L2", "M1" })
                    T.True(b.Usable(address), $"explicit resolution or small measurement {address}");
                T.True(b.V("M1").Number == step && b.V("L2").Number == 1, "small reading and spill");
            }
        }

        // An observed difference can be exactly the same size as a residue.
        // Only the origin of the number distinguishes them.
        var t = new Book();
        double tiny = Math.ScaleB(1, -54);
        t.Set("A1", 0.1).Set("B1", 0.2).Set("C1", 0.3).Set("A2", tiny)
         .F("D1", "=(A1+B1-C1)").F("E1", "=IFERROR(N(D1),9)")
         .F("F1", "=IF(A1+B1-C1=0,0,1)").F("G1", "=ABS(A1+B1-C1)<1E-9")
         .F("H1", "=ABS(A1+B1-C1)<1E-18").F("I1", "=2^(-54)")
         .F("J1", "=ROUND(A1+B1-C1,12)").F("K1", "=ROUND(A1+B1-C1,17)")
         .F("L1", "=(A1+B1-C1)*86400").F("M1", "=A2")
         .F("N1", "=(A1+B1-C1)+2").F("O1", "=0<(A1+B1-C1)")
         .F("P1", "=1E-9>ABS(A1+B1-C1)").Calc();
        foreach (char c in "DEFHKLO") T.True(!t.Usable($"{c}1"), $"residue or decision {c}");
        foreach (char c in "GIJMNP") T.True(t.Usable($"{c}1"), $"unchanged outcome or observation {c}");
        T.True(t.V("D1").Number == tiny && t.V("I1").Number == tiny && t.V("M1").Number == tiny &&
            t.V("N1").Number == 2 && t.V("J1").Number == 0, "keep the arithmetic and the readings");
    }

    static void ScaledTotals()
    {
        var b = new Book();
        b.Set("A1", 166.03).Set("B1", 37.9).Set("A2", 0.5).Set("B2", 1);
        b.F("D1", "=SUMPRODUCT(A1:A2,B1:B2)").F("D2", "=A1*B1");
        for (int i = 1; i <= 2; ++i)
            b.F($"E{i}", $"=D{i}*2^40").F($"F{i}", $"=IFERROR(N(E{i}),-7)")
             .F($"G{i}", $"=IF(E{i}=2*INT(E{i}/2),91,103)");
        b.F("H1", "=D1:D2*2^40").Calc();
        foreach (var c in "EFGH")
            for (int i = 1; i <= 2; i++)
                T.True(!b.Usable($"{c}{i}") && b.Usable($"D{i}"), $"parity {c}{i}");
        b.F("D2", "=PRODUCT(A1,B1)").F("I2", "=PRODUCT(A1:B1,2^40)")
         .F("J2", "=SUBTOTAL(6,A1:B1)*2^40")
         .F("K2", "=IF(PRODUCT(A1,B1)*2^40=2*INT(PRODUCT(A1,B1)*2^39),91,103)").Calc();
        foreach (var c in "EFGHIJK") T.True(!b.Usable($"{c}2"), $"product {c}2");
        b.F("L2", "=IF(MMULT(A1,B1)*2^40=2*INT(MMULT(A1,B1)*2^40/2),91,103)")
         .F("M2", "=IF(A1*B1/2^-40=2*INT(A1*B1/2^-39),91,103)").Calc();
        T.True(!b.Usable("L2") && !b.Usable("M2"), "inline array and quotient parity");
        b.F("N2", "=IF(D2*2^40=2*INT(D2*2^40/2),91,103)").F("O2", "=INT(D2*2^40)").Calc();
        T.True(!b.Usable("N2") && !b.Usable("O2"), "scaled inside a reader");
        b.F("P1", "=INT(2^52+1)").F("Q1", "=INT(-(2^52+1))").F("R1", "=INT(4.1*100)").Calc();
        T.True(b.Usable("P1") && b.V("P1").Number == 4503599627370497 &&
            b.Usable("Q1") && b.V("Q1").Number == -4503599627370497 && b.V("R1").Number == 410,
            "INT keeps whole numbers and tolerates decimal input noise");
        b.Set("A1", 0.1).Set("B1", 0.2).Set("A2", -0.02)
         .F("D2", "=MMULT(TRANSPOSE(A1:A2),B1:B2)")
         .F("I1", "=D1*1E16").F("J1", "=D1*2^58+0.5").F("K1", "=D1/2^-58")
         .F("L1", "=SUMPRODUCT(A1:A2,B1:B2)*1.5*2^58")
         .F("M1", "=D1+5").F("E1", "=D1*2^58").F("E2", "=D2*2^58")
         .F("H1", "=D1:D2*2^58").Calc();
        T.True(b.Usable("D1") && b.V("D1").Number == 0 && b.Usable("M1"), "accurate unscaled total");
        foreach (var c in "EFGHIJKL") T.True(!b.Usable($"{c}1"), $"magnified residual {c}1");
        b.W.VerifySaved();
        b.W.ReleaseHolds();
        foreach (var c in "EFGHIJKL") T.True(!b.Usable($"{c}1"), $"after acceptance {c}1");
        b.F("P2", "=INT((2^51+1)/2)").F("Q2", "=INT(-(2^51+1)/2)").Calc();
        T.True(b.Usable("P2") && b.V("P2").Number == 1125899906842624 &&
            b.Usable("Q2") && b.V("Q2").Number == -1125899906842625, "large signed fractions");
        b.Set("D3", 288230376151711744.0).Set("D4", 1.5);
        string[] factors = [
            "PRODUCT(D1,D3)", "SUMPRODUCT(D1,D3)", "INDEX(MMULT(D1,D3),1,1)",
            "PRODUCT(1,D1,D3)", "SUMPRODUCT(D1,1,D3)", "PRODUCT(D1,D3)+0.5",
            "SUMPRODUCT(SUMPRODUCT(A1:A2,B1:B2),D3)", "IF(TRUE,PRODUCT(D1,D3),-7)",
            "SUMPRODUCT(D1:D4,{1E16;0;0;1})"
        ];
        for (int j = 1; j <= factors.Length; j++)
            b.F($"U{j}", "=" + factors[j-1]).F($"V{j}", $"=IFERROR(N(U{j}),-7)");
        b.F("S1", "=SUMPRODUCT(D1,1)").F("S2", "=PRODUCT(D1,1)").Calc();
        T.True(b.Usable("S1") && b.Usable("S2"), "a copy of the accurate zero");
        for (int j = 1; j <= factors.Length; j++)
            T.True(!b.Usable($"U{j}") && !b.Usable($"V{j}"), factors[j-1]);
        b.Set("A1", 0.5).Set("B1", 0.5).Set("A2", -0.25).Calc();
        foreach (var c in "EFGHIJK") T.True(b.Usable($"{c}2"), $"stable product {c}2");
        foreach (var c in "EFGHIJKL") T.True(b.Usable($"{c}1"), $"exact control {c}1");
    }

    static void CloseProducts()
    {
        // Excel on Windows gives 1. Excel on the Mac gives 0. A product
        // by itself is still useful, its amplified rounding error is not.
        foreach (string term in new[] { "166.03*37.9", "A1", "SUMPRODUCT(166.03,37.9)" })
        {
            var b = new Book().F("A1", "=166.03*37.9");
            string residual = $"(({term}-103096926*2^-14)-13958643*2^-40)*2^40";
            b.F("B1", "=" + residual).F("B2", "=IFERROR(N(B1),-7)");
            b.F("C1", "=" + residual + "+SEQUENCE(1,2,0)");
            var next = b.W.AddSheet("Read");
            b.F("A1", "=SUM(Sheet1!C1:D1)", next);
            void Check()
            {
                T.True(b.Usable("A1") && b.V("A1").Number == 166.03 * 37.9, $"ordinary product {term}");
                foreach (string c in new[] { "B1", "B2", "C1", "D1" }) T.True(!b.Usable(c), $"residual {term} {c}");
                T.True(!b.Usable("A1", next), $"residual reader {term}");
            }
            b.Calc();
            Check();
            b.W.VerifySaved();
            b.W.ReleaseHolds();
            Check();
        }
    }

    static void SumProductChoices()
    {
        // The two desktops differ by a single binary step in the product,
        // enough to include the second observation only on the Mac.
        foreach (string term in new[] { "SUMPRODUCT(A1:A2,B1:B2)", "SUMPRODUCT(A1:A2*B1:B2)",
            "SUMPRODUCT(A1:A2,B1:B2,{1;1})", "SUM(A1:A2*B1:B2)", "A2*B2" })
        {
            var b = new Book().Set("A1", 0).Set("A2", 0.7).Set("B1", 1).F("B2", "=1-5/1E15");
            b.Set("A5", 0.2).Set("A6", 0.699999999999997).Set("B5", 3).Set("B6", 8);
            b.F("C1", "=" + term).F("D1", "=\"<=\"&C1");
            b.F("E1", $"=MAXIFS(B5:B6,A5:A6,\"<=\"&{term})");
            b.F("F1", $"=COUNTIF(A5:A6,\"<=\"&{term})");
            b.F("G1", "=MAXIFS(B5:B6,A5:A6,D1)").F("H1", "=IFERROR(F1,-1)");
            b.F("I1", "=COUNTIF(A5:A6,\"<=\"&ROUND(C1,6))");
            b.Calc();
            T.True(b.Usable("C1") && b.V("C1").Number == 0.7 * (1 - 5 / 1E15), $"numeric {term}");
            foreach (string cell in new[] { "D1", "E1", "F1", "G1", "H1" })
                T.True(!b.Usable(cell), $"uncertain {term} in {cell}");
            T.True(b.Usable("I1") && b.V("I1").Number == 2, $"rounded {term}");
            b.Set("A2", 0.4).Calc();
            T.True(b.Usable("H1") && b.V("H1").Number == 1 && b.Usable("G1") && b.V("G1").Number == 3, $"stable {term}");
        }
    }

    static void CriterionHelper()
    {
        // Excel on both desktops produces 0.2220446049250313 here, while
        // the local cube root is exact. Totals alone cannot reveal that.
        foreach (string root in new[] { "8^(1/3)", "POWER(8,1/3)" })
        foreach (double extra in new[] { 0, 0.5 })
        {
            string x = $"(2-{root})*1E15" + (extra == 0 ? "" : "+0.5");
            var b = new Book().Set("A1", 0).Set("A2", 0.1).Set("A3", 0.6);
            var next = b.W.AddSheet("Read");
            b.F("H1", "=" + x).F("B1", "=\"<=\"&(" + x + ")").F("B2", "=\"<=\"&H1");
            b.F("C1", "=COUNTIF(A1:A3,B1)").F("C2", "=COUNTIF(A1:A3,B2)");
            b.F("C3", "=COUNTIF(A1:A3,\"<=\"&H1)").F("C4", "=COUNTIF(A1:A3,\"<=\"&(" + x + "))");
            for (int r = 1; r <= 4; r++)
                b.F($"D{r}", $"=IFERROR(N(Sheet1!C{r}),-7)", next);
            void Check()
            {
                T.True(!b.Usable("B1") && !b.Usable("B2"), $"disputed group label {x}");
                for (int r = 1; r <= 4; r++)
                    T.True(!b.Usable($"C{r}") && !b.Usable($"D{r}", next), $"uncertain threshold {x}, row {r}");
            }
            b.Calc();
            Check();
            b.W.VerifySaved();
            b.W.ReleaseHolds();
            Check();
            b.Set("H1", 1).Calc();
            T.True(b.Usable("C2") && b.Usable("D2", next) && b.V("C2").Number == 3, "stable helper");
            b.F("H1", "=" + x).Calc();
            Check();
        }
    }

    static void ThresholdMidpoints()
    {
        // Windows and Mac Excel can choose different rows on these same bits.
        var b = new Book();
        b.Set("B1", 3).Set("B2", 8).Set("C1", 1).Set("C2", 1.00500000000001);
        b.F("D1", "=\"<=\"&A1").F("E1", "=MAXIFS(B1:B2,C1:C2,D1)");
        b.F("F1", "=SUMIF(C1:C2,\"<=\"&A1,B1:B2)").F("G1", "=IFERROR(N(E1),17)");
        b.F("H1", "=COUNTIF(C1:C2,\"<=\"&ROUND(A1,14))").F("I1", "=COUNTIF(C1:C2,\"<=\"&ROUND(A1,12))");
        b.F("J1", "=CONCAT(\"<=\",-A1)").F("K1", "=C2<=A1");
        string[] held = ["D1", "E1", "F1", "G1", "H1", "J1"];
        foreach (string formula in new[] { "=1+22517998136875/2^52", "=1.005*(1+5/1E15)" })
        {
            b.F("A1", formula).Calc();
            T.True(b.Usable("A1") && b.Usable("I1") && b.V("I1").Number == 1 && b.Usable("K1"), "ordinary comparison and coarser ROUND");
            foreach (string cell in held) T.True(!b.Usable(cell), $"disputed threshold {cell}");
            foreach (double delta in new[] { -1, 1 })
            {
                b.Set("A1", 1 + (22517998136875d + delta) / (1L << 52)).Calc();
                foreach (string cell in held) T.True(b.Usable(cell), $"neighbour {cell} {delta}");
                T.True(b.V("E1").Number == (delta < 0 ? 3 : 8), "changed membership");
            }
        }
    }

    static void NumericCriteriaText()
    {
        foreach (double x in new[] { 0, -0.0, 1, 1.25, 1.234567890123455, 999999999999999d, 1e15,
                                      1e19, 1e20, 1e-19, 1e-20, 1e-100, 1e-300, 1e300 })
            foreach (double v in new[] { x, -x, Math.BitIncrement(x), Math.BitDecrement(x) })
                foreach (var op in new[] { "<", ">=", "<=", "<>" })
                    T.True(Value.NumberText(v, 20, op) == op + Value.NumberText(v), $"criterion {op} {v:R}");
        T.True(Value.NumberText(-999999999999999d) == "-999999999999999", "signed integer");
        T.True(Value.NumberText(1e20) == "1E+20" && Value.NumberText(1e20, 21) == "100000000000000000000", "width");
        T.True(Value.NumberText(0.00000000000000000001) == "1E-20", "negative exponent");
    }

    // Both desktop Excels put 8^(1/3) one step below 2. A changed cohort can
    // move an average or an extreme by a last digit which a later calculation exposes.
    static void CloseGroups()
    {
        const string key = "=(2-8^(1/3))*1";
        var b = new Book().Set("A1", "Key").Set("B1", "Value").Set("C1", "Weight")
            .Set("A2", -1).Set("B2", 1).Set("C2", 1)
            .F("A3", key).Set("B3", 1.00000000000001).Set("C3", 1e-14)
            .Set("D1", "Key").Set("D2", "<=0").Set("E1", "Key").Set("E2", "<1");
        var read = b.W.AddSheet("Read");
        string[] sensitive = [
            "MAXIFS(B2:B3,A2:A3,\"<=0\")", "MINIFS(C2:C3,A2:A3,\"<=0\")",
            "AVERAGEIF(A2:A3,\"<=0\",B2:B3)", "AVERAGEIFS(B2:B3,A2:A3,\"<=0\")",
            "SUMIF(A2:A3,\"<=0\",C2:C3)", "SUMIFS(C2:C3,A2:A3,\"<=0\")",
            "DMAX(A1:C3,2,D1:D2)", "DAVERAGE(A1:C3,2,D1:D2)", "DSUM(A1:C3,3,D1:D2)"
        ];
        for (int i = 0; i < sensitive.Length; i++)
        {
            b.F($"F{i+1}", "=" + sensitive[i]).F($"G{i+1}", $"=({sensitive[i]}-1)*1E14");
            b.F($"A{i+1}", $"=IFERROR((Sheet1!F{i+1}-1)*1E14,-7)", read);
        }
        b.F("H1", "=MAXIFS(B2:B3,A2:A3,\"<1\")").F("H2", "=DSUM(A1:C3,3,E1:E2)")
            .Set("I1", 1).Set("I2", 1).F("J1", "=8^(1/3)").Set("J2", 1)
            .F("H3", "=MAXIFS(J1:J2,I1:I2,1)").F("H4", "=AVERAGEIF(I1:I2,1,J1:J2)");
        void Check(bool safe)
        {
            b.Calc();
            for (int i = 1; i <= sensitive.Length; i++)
                T.True(b.Usable($"F{i}") == safe && b.Usable($"G{i}") == safe && b.Usable($"A{i}", read) == safe,
                    $"conditional measure {sensitive[i-1]}, safe {safe}");
            for (int i = 1; i <= 4; i++) T.True(b.Usable($"H{i}"), $"stable measure H{i}");
        }
        Check(false);
        b.W.VerifySaved(); b.W.ReleaseHolds(); Check(false);
        b.Set("A3", 0); Check(true);
        b.F("A3", key); Check(false);
    }

    static void WarmExtremes()
    {
        // Once a range is indexed, leave just one question. A measurement edit
        // should rebuild its winners straight away, without reusing stale rows.
        foreach (bool minimum in new[] { false, true })
        {
            var b = new Book();
            for (int i = 1; i <= 320; i++)
                b.Set($"A{i}", i).Set($"B{i}", minimum ? -i : i);
            string function = minimum ? "MINIFS" : "MAXIFS";
            string formula = $"={function}(B1:B320,A1:A320,\"<=320\")";
            for (int i = 1; i <= 96; i++) b.F($"C{i}", formula);
            b.Calc();
            long indexed = b.W.Calc.Cache.HeldNow;
            T.True(indexed == 320 + 80 + 80, $"{function}: expected sort space, key order and winners");
            for (int i = 2; i <= 96; i++) b.Clear($"C{i}");
            foreach (int first in new[] { 999, 1 })
            {
                b.Set("B1", minimum ? -first : first).Calc();
                int expected = (minimum ? -1 : 1) * Math.Max(320, first);
                T.True(b.Usable("C1") && b.V("C1").Number == expected, $"{function}: changed winner");
                T.True(b.W.Calc.Cache.HeldNow == indexed, $"{function}: first query should replace the winner index");
            }
            // A key edit changes the order and must start over.
            b.Set("A320", 321).Calc();
            T.True(b.Usable("C1") && b.V("C1").Number == (minimum ? -319 : 319), $"{function}: changed key");
            T.True(b.W.Calc.Cache.HeldNow < indexed, $"{function}: key edit kept an obsolete index");
        }
    }

    static void OverlappingExtremes()
    {
        // The initial measurements set a new maximum at every row. Changing the shared measurements must
        // replace the winners without accumulating copies of the key columns.
        const int rows = 2048, ranges = 24, questions = 80;
        var b = new Book();
        for (int i = 0; i < rows + ranges; i++)
        {
            b.S.SetNumber(i, 0, i + 1);
            if (i < rows) b.S.SetNumber(i, 1, i + 1);
        }
        for (int j = 0; j < ranges; j++)
            for (int k = 0; k < questions; k++)
            {
                int r = j * questions + k + 1;
                b.Set($"C{r}", rows + j - k);
                b.F($"D{r}", $"=MAXIFS(B1:B{rows},A{1 + j}:A{rows + j},\"<=\"&C{r})");
            }

        var cache = b.W.Calc.Cache;
        foreach (int first in new[] { 1, 5000, 1 })
        {
            b.Set("B1", first).Calc();
            for (int j = 0; j < ranges; j++)
                for (int k = 0; k < questions; k++)
                {
                    string cell = $"D{j * questions + k + 1}";
                    T.True(b.Usable(cell) && b.V(cell).Number == Math.Max(first, rows - k), cell);
                }
            // Count in units of eight bytes, independent of GC timing. Allow
            // one temporary sort column plus two two-byte offsets per row.
            long budget = rows + (long)ranges * rows / 2;
            T.True(cache.HeldNow == budget, $"range cache held {cache.HeldNow}, expected {budget}");
        }
        cache.Clear();
        T.True(cache.HeldNow == 0 && cache.KeptCount == 0, "overlapping ranges released");

        // Last offset 65535 fits in a ushort. The next one must not wrap.
        foreach (int n in new[] { 65_536, 65_537 })
        {
            var large = new Book();
            for (int i = 0; i < n; i++)
            {
                large.S.SetNumber(i, 0, i + 1);
                large.S.SetNumber(i, 1, -i);
            }
            for (int i = 1; i <= questions; i++)
                large.F($"C{i}", $"=MINIFS(B1:B{n},A1:A{n},\"<={n}\")");
            foreach (int last in new[] { n, n + 1, n })
            {
                large.Set($"A{n}", last).Calc();
                int best = last == n ? 1 - n : 2 - n;
                for (int i = 1; i <= questions; i++)
                    T.True(large.Usable($"C{i}") && large.V($"C{i}").Number == best, $"MINIFS {last} C{i}");
            }
        }
    }

    static void RepeatedExtremes()
    {
        // Each direction and each function gets its own book so each has a
        // chance to build the index. A second value column must not reuse it.
        static List<string> Read(string function, string op, bool normal = false)
        {
            var b = new Book();
            var other = b.W.AddSheet("Prices");
            for (int i = 0; i < 320; i++)
            {
                b.S.SetNumber(i, 0, i % 17 - 8);
                other.SetNumber(i, 0, i % 37 - 18);
                other.SetNumber(i, 1, 20 - i % 31);
            }
            // The normal cache should still scan at 64 questions, then build
            // the index during the next group. Use the same cutoffs on both sides.
            void Questions(int first, int last)
            {
                for (int i = first; i <= last; i++)
                {
                    b.Set($"B{i}", (i - 1) % 24 - 12);
                    string arg = $"A$1:A$320,\"{op}\"&B{i}";
                    b.F($"C{i}", $"={function}(Prices!A$1:A$320,{arg})");
                    b.F($"D{i}", $"=IFERROR(C{i},-777)");
                    b.F($"E{i}", $"={function}(Prices!B$1:B$320,{arg})");
                }
            }
            Questions(1, 64);
            b.Calc();
            var seen = new List<string>();
            for (int r = 0; r < 64; r++)
                for (int c = 2; c <= 4; c++) seen.Add(Shown(b, r, c));
            long before = b.W.Calc.Cache.HeldNow;
            Questions(65, 96);
            for (int turn = 0; turn < 9; turn++)
            {
                if (turn == 1) other.SetNumber(0, 0, function == "MAXIFS" ? 999 : -999);
                if (turn == 2) b.Set("A1", 8);
                if (turn == 3) other.Clear(0, 0);
                if (turn == 4) other.SetText(0, 0, "999");
                if (turn == 5) other.SetValue(0, 0, Value.Err(ErrorCode.NA));
                if (turn == 6) other.SetFormula(0, 0, "=3+4");
                if (turn == 7) { other.SetNumber(0, 0, -18); b.Set("A1", -8); }
                if (turn == 8) b.Clear("A1");
                b.Calc();
                if (normal && turn == 0)
                {
                    // One shared sort column and 320 two-byte key positions at 64.
                    // Another 320 two-byte positions hold the winners at 96.
                    T.True(before == 320 + 80 && b.W.Calc.Cache.HeldNow == before + 80,
                        $"{function} {op}: expected one winner index added between 64 and 96");
                }
                for (int r = 0; r < 96; r++)
                    for (int c = 2; c <= 4; c++) seen.Add(Shown(b, r, c));
            }
            return seen;
        }

        try
        {
            foreach (string name in new[] { "MAXIFS", "MINIFS" })
                foreach (string op in new[] { "<", "<=", ">", ">=" })
                {
                    RangeCache.KeepNothing();
                    var scan = Read(name, op);
                    RangeCache.KeepAlways(false);
                    var normal = Read(name, op, true);
                    for (int i = 0; i < scan.Count; i++)
                        T.True(normal[i] == scan[i], $"normal {name} {op} at {i}: {scan[i]} became {normal[i]}");
                    RangeCache.KeepAlways(true);
                    var indexed = Read(name, op);
                    for (int i = 0; i < scan.Count; i++)
                        T.True(indexed[i] == scan[i], $"{name} {op} at {i}: {scan[i]} became {indexed[i]}");
                }

            // These standard deviations are tied in decimal arithmetic. A
            // different last figure can change the largest or smallest result.
            foreach (bool minimum in new[] { false, true })
            {
                var b = new Book();
                double[][] triples = [[6.4, 5.4, 8.4], [7.7, 8.7, 5.7], [5.7, 3.7, 6.7], [5.7, 8.7, 7.7]];
                for (int i = 0; i < 320; i++)
                {
                    double[] xyz = i < 4 ? triples[i] : [0, 20, 40];
                    for (int j = 0; j < 3; j++) b.S.SetNumber(i, j, xyz[j]);
                    b.F($"D{i + 1}", $"=STDEV.S(A{i + 1}:C{i + 1})");
                    b.S.SetNumber(i, 4, minimum ? -xyz[1] : xyz[1]);
                }
                string name = minimum ? "MINIFS" : "MAXIFS";
                b.F("F1", $"={name}(E1:E320,D1:D320,\"<=\"&D1)").F("G1", "=IFERROR(F1,0)");
                b.F("F2", $"={name}(E1:E320,D1:D320,\"<0\")");
                foreach (double x in new[] { 8.7, 1, 8.7 })
                {
                    b.Set("E2", minimum ? -x : x).Set("E4", minimum ? -x : x).Calc();
                    T.True(!b.Usable("F1") && !b.Usable("G1"), $"ambiguous {name} or reader available");
                    T.True(b.Usable("F2") && b.V("F2").Number == 0, $"empty {name}");
                }
            }
        }
        finally { RangeCache.KeepAlways(false); }
    }

    static void ScalarSumBudget()
    {
        const int n = 256;
        foreach (int bytes in new[] { 18 * n - 1, 18 * n, 27 * n - 1, 27 * n, 36 * n })
        {
            var b = new Book();
            b.W.FormulaMemoryLimit = bytes;
            for (int i = 0; i < n; i++)
            {
                b.S.SetNumber(i, 0, i);
                b.S.SetNumber(i, 1, 1);
                b.S.SetFormula(i, 2, $"=LN(A{i + 1}+1)");
            }
            b.S.SetFormula(0, 3, "=SUM(IF(A1:A256>A1,1,0))", FormulaKind.Dynamic);
            b.S.SetFormula(1, 3, "=SUM(IF(A1:A256>A1,B1:B256,0))", FormulaKind.Dynamic);
            b.S.SetFormula(2, 3, "=SUM(IF(C1:C256>C1,1,0))", FormulaKind.Dynamic);
            b.F("E1", "=IFERROR(D1,0)").F("E3", "=IFERROR(D3,0)").Calc();
            T.True(bytes < 27 * n ? !b.Usable("D2") : b.Usable("D2") && b.V("D2").Number == 255, $"range limit {bytes}");
            T.True(bytes < 27 * n ? !b.Usable("D3") : b.V("D3").IsNumber && b.V("D3").Number == 255, $"log limit {bytes}");
            foreach (string at in new[] { "D1", "E1" })
                T.True(bytes < 18 * n ? !b.Usable(at) : b.Usable(at) && b.V(at).Number == 255, $"{at} limit {bytes}");
        }
    }

    static void FilteredCuts()
    {
        // Four different thresholds often admit the same observations.
        // A different column, the opposite direction or an edit to the
        // weights must not inherit a previous answer for the same count.
        static List<string> Read()
        {
            var b = new Book();
            for (int i = 1; i <= 1024; i++)
            {
                b.S.SetNumber(i - 1, 0, i);
                b.S.SetNumber(i - 1, 1, (i % 17 - 8) / 10.0);
                b.S.SetNumber(i - 1, 2, i % 4 == 0 ? 0 : 1);
                b.S.SetNumber(i - 1, 3, i / 8.0);
            }
            b.Set("B4", 1E16).Set("B8", 1).Set("B12", -1E16);
            for (int i = 1; i <= 512; i++)
            {
                string test = $"A1:A1024,\"<\"&A{i},C1:C1024,\"<1\"";
                b.F($"E{i}", $"=SUMIFS(B1:B1024,{test})")
                    .F($"F{i}", $"=AVERAGEIFS(B1:B1024,{test})")
                    .F($"G{i}", $"=COUNTIFS({test})")
                    .F($"H{i}", $"=SUMIFS(D1:D1024,{test})")
                    .F($"I{i}", $"=SUMIFS(B1:B1024,A1:A1024,\">=\"&A{i},C1:C1024,\"<1\")")
                    .F($"J{i}", $"=IFERROR(N(E{i}),-711)");
            }
            var results = new List<string>();
            for (int pass = 0; pass < 6; pass++)
            {
                if (pass == 1) b.Set("B16", 62.125); // measure only
                if (pass == 2) b.Set("C16", 1).Set("C17", 0); // membership swap
                if (pass == 3) b.Set("A17", 620); // key only
                if (pass == 4) b.F("B17", "=1/0");
                if (pass == 5) b.Set("A17", 17).Set("C17", 1).Set("C16", 0).Set("B16", 0.8).Set("B17", -0.8);
                b.Calc();
                for (int i = 0; i < 512; i++)
                    for (int j = 4; j <= 9; j++) results.Add(Shown(b, i, j));
            }
            return results;
        }

        try
        {
            RangeCache.KeepNothing();
            var expected = Read();
            RangeCache.KeepAlways(false);
            var actual = Read();
            for (int i = 0; i < expected.Count; i++)
                T.True(actual[i] == expected[i], $"filtered cut {i}: {expected[i]} became {actual[i]}");
        }
        finally { RangeCache.KeepAlways(false); }

        var book = new Book();
        double x = 1.125;
        for (int i = 0; i < 401; i++) book.S.SetNumber(i, 0, x + Math.ScaleB(i - 200, -52));
        var stats = book.W.Calc.Cache.Get(new RangeArea(book.S, 0, 0, 400, 0));
        _ = stats.Sorted;
        foreach (double near in new[] { 0, 4.1 * Math.ScaleB(x, -49), Math.ScaleB(x, -48) })
            for (int j = -210; j <= 210; j++)
            {
                double cut = x + Math.ScaleB(j, -52);
                var (lower, upper) = stats.PositionAsTested(cut, near);
                T.True(stats.OneBoundary(cut, near, false) == lower && stats.OneBoundary(cut, near, true) == upper,
                    $"one-sided cut {j}, radius {near}");
            }
        foreach (string text in new[] { "0.0", "-0.00000000000001", "1.125", "1.005000000000005",
            "12345678901234.5", "000.012", "0.7%", "1.25e-7", "-99999999999999.9" })
            foreach (string op in new[] { "<", "<=", ">", ">=" })
            {
                var test = Criterion.Parse(Value.Str(op + text));
                T.True(test.IsNumberTest && Value.TryReadNumber(text, out double n, asTest: true) &&
                    test.Number == n, $"numeric criterion {op}{text}");
            }
    }

    static void RepeatedCuts()
    {
        const int n = 545, queries = 137;
        static List<string> Read()
        {
            var b = new Book();
            for (int i = 0; i < n; i++)
            {
                int k = i * 137 % n;
                b.S.SetNumber(i + 6, 0, k is >= 253 and < 260 ? 255 : k);
                b.S.SetNumber(i + 1, 1, (i * 7 % 23 - 11) / 10.0);
                b.S.SetNumber(i + 3, 2, i % 5);
            }
            b.Set("B2", 1E16).Set("B3", 1).Set("B4", -1E16);
            string[] expressions =
            [
                "COUNTIFS(A7:A551,Q,C4:C548,\"<4\")",
                "SUMIFS(B2:B546,A7:A551,Q,C4:C548,\"<4\")",
                "AVERAGEIFS(B2:B546,A7:A551,Q,C4:C548,\"<4\")",
                "SUMPRODUCT((A7:A551@X)*(C4:C548<4)*B2:B546)",
                "SUMPRODUCT((A7:A551@X)*(C4:C548<4))",
                "SUM(IF(A7:A551@X,B2:B546,0))",
                "SUM(IF(A7:A551@X,6300000,0))",
                "SUMIF(A7:A551,Q,B2:B546)",
                "IFERROR(N(E#),-711)"
            ];
            string[] ops = ["<", ">=", ">", "<="];
            for (int j = 0; j < expressions.Length; j++)
                for (int i = 0; i < queries; i++)
                {
                    string op = ops[i % 4], cell = "A" + (7 + i * 4);
                    string f = expressions[j].Replace("Q", $"\"{op}\"&{cell}").Replace("@X", op + cell).Replace("#", (i + 1).ToString());
                    b.S.SetFormula(i, 3 + j, "=" + f, FormulaKind.Dynamic);
                }
            var results = new List<string>();
            for (int pass = 0; pass < 6; pass++)
            {
                if (pass == 1) b.Set("C4", 4).Set("C8", 0); // same count, different members
                if (pass == 2) b.Set("B300", -17.75);
                if (pass == 3) b.Set("A8", 255);
                if (pass == 4) b.Set("C8", "text");
                if (pass == 5) b.Set("C4", 0).Set("C8", 4).Set("A8", 137).Set("B300", (298 * 7 % 23 - 11) / 10.0);
                b.Calc();
                for (int j = 0; j < expressions.Length; j++)
                    for (int i = 0; i < queries; i++) results.Add(Shown(b, i, 3 + j));
            }
            return results;
        }

        try
        {
            RangeCache.KeepNothing();
            var plain = Read();
            foreach (bool always in new[] { false, true })
            {
                RangeCache.KeepAlways(always);
                var indexed = Read();
                for (int i = 0; i < plain.Count; i++)
                    T.True(plain[i] == indexed[i], $"always {always}, reading {i}: {plain[i]} became {indexed[i]}");
            }
        }
        finally { RangeCache.KeepAlways(false); }
    }


    static void DenseCriteria()
    {
        List<string> Answers()
        {
            var b = new Book();
            for (int r = 0; r < 320; r++)
            {
                b.S.SetNumber(r, 0, (r % 11 - 5) / 10.0);
                b.S.SetNumber(r, 1, r % 3 == 0 ? 1e16 : r % 3 == 1 ? 1 : -1e16);
                b.S.SetNumber(r, 2, r % 9);
                b.S.SetFormula(r, 3, $"=A{r + 1}*3");
            }
            string[] expressions =
            [
                "SUMIF(D1:D320,K,B1:B320)", "AVERAGEIF(D1:D320,K)",
                "SUMIFS(B1:B320,D1:D320,K,C1:C320,\"<5\")", "SUMIFS(D1:D320,D1:D320,K,C1:C320,\">=5\")",
                "COUNTIFS(D1:D320,K,C1:C320,\">5\")", "MAXIFS(B1:B320,D1:D320,K)",
                "MINIFS(B1:B320,D1:D320,K)", "AVERAGEIFS(A1:A320,D1:D320,K,C1:C320,\"<=2\")"
            ];
            int k = 0;
            foreach (string op in new[] { ">", "<", ">=", "<=" })
                foreach (string arg in new[] { "D1", "D3", "D6", "D11", "0.3", "0.300000000000001", "-2", "2" })
                    foreach (string expression in expressions)
                        b.S.SetFormula(k++, 4, "=" + expression.Replace("K", $"\"{op}\"&{arg}"));
            var result = new List<string>();
            for (int turn = 0; turn < 6; turn++)
            {
                if (turn == 1) b.S.SetNumber(2, 0, Math.BitIncrement(0.1));
                if (turn == 2) b.S.Clear(101, 2);
                if (turn == 3) b.S.SetValue(204, 1, Value.Err(ErrorCode.NA));
                if (turn == 4) b.S.SetText(101, 2, "3");
                if (turn == 5) { b.S.SetNumber(101, 2, 2); b.S.SetNumber(204, 1, 1e16); b.S.SetNumber(2, 0, -0.3); }
                b.Calc();
                for (int i = 0; i < k; i++) result.Add(Shown(b, i, 4));
            }
            return result;
        }

        try
        {
            RangeCache.KeepNothing();
            var slow = Answers();
            RangeCache.KeepAlways(true);
            var fast = Answers();
            for (int i = 0; i < slow.Count; i++)
                T.True(slow[i] == fast[i], $"observation {i}: {slow[i]} became {fast[i]}");
        }
        finally { RangeCache.KeepAlways(false); }
    }

    static void Many()
    {
        var b = Cells();
        const int rows = 4000;
        // A chain: the last cell holds what came from the first.
        b.F("S1", "=SUM(0.7,0.2,0.1)");
        for (int i = 2; i <= rows; i++) b.F($"S{i}", $"=S{i - 1}");
        b.F("U1", $"=OFFSET(A1,S{rows},0)").F("U2", $"=OFFSET(A1,ROUND(S{rows},9),0)").F("U3", $"=IF(S{rows}=1,1,0)");
        for (int i = 1; i <= rows; i++) b.F($"V{i}", $"=AVERAGE({i % 97},{i % 89},0.1)").F($"W{i}", $"=IF(V{i}>30,1,0)").F($"X{i}", $"=RANK(V{i},V:V)");
        b.F("U4", "=MATCH(MAX(V:V),V:V,0)").F("U5", "=SUM(W:W)").F("U6", "=COUNTIF(V:V,\">30\")").F("U7", "=OFFSET(A1,SUM(S:S)-3999,0)").Calc();
        T.True(!b.Usable("U1") && b.Usable("U2") && b.Usable("U3") && b.Usable("U5") && b.Usable("U6"), "at the end of a long chain");
        T.True(b.V("U5").Number == b.V("U6").Number, "counted in two ways");
        T.True(b.Usable("U4"), "the largest is found where it is");
        T.True(!b.Usable("U7"), "a total of thousands of such numbers");
        int usable = 0;
        for (int i = 1; i <= rows; i++) if (b.Usable($"W{i}")) usable++;
        T.True(usable == rows, $"{usable} of {rows} comparisons far from the step are for use");
        b.S.SetNumber(0, 21, 0.5); b.Calc();
        T.True(b.Usable("U5") && b.Usable("W1") && !b.Usable("U1"), "after an edit in a column of such numbers");
    }

    static readonly string[] Numbers = ["0.1", "0.2", "0.3", "0.6", "0.7", "0.9", "1", "1.4", "2", "3", "8", "27", "0.5", "-1", "10", "81", "64", "0", "1.1", "3.3"];
    /// <summary>X, Y and Z are cells, R and Q ranges of one column.</summary>
    static readonly string[] Kinds =
    [
        "SUM(R)", "AVERAGE(R)", "X^(1/3)", "POWER(X,0.25)", "LN(EXP(X))", "X+Y", "X-Y", "X*Y", "X/Y", "(X-Y)*1E15", "X*1", "ROUND(X,6)", "ROUND((X-Y)*1E16,0)", "IF(X=Y,1,2)", "IF(X-Y=0,X,Y)",
        "IF(X>Y,1,0)", "IF(X>=Y,X,Z)", "OFFSET($A$1,ABS(X),0)", "CHOOSE(X,Y,Z,3)", "MATCH(X,R,0)", "MATCH(X,R,1)", "VLOOKUP(X,R,1,FALSE)", "XLOOKUP(X,R,Q,-1)", "RANK(X,R)", "COUNTIF(R,X)", "SUMIF(R,\">\"&X)",
        "SUMIF(R,X,Q)", "MAX(R)", "MIN(R)", "SMALL(R,X)", "LARGE(R,2)", "MEDIAN(R)", "STDEV(R)", "VAR(R)", "SLOPE(R,Q)", "INTERCEPT(R,Q)", "CORREL(R,Q)", "IFERROR(X/Y,Z)", "IFERROR(MATCH(X,R,0),0)", "LET(v,X,v*Y-v)",
        "LET(v,X^(1/3),IF(v-X^(1/3)=0,v,0))", "SUM(MAP(R,LAMBDA(x,x^(1/3))))", "SUM(OFFSET($A$1,0,0,X,1))", "INT(X)", "SIGN(X-Y)", "MOD(X,Y)", "SUMPRODUCT((R>X)*1)", "SUMPRODUCT(R,Q)", "INDEX(R,X)", "SUM(A:A)", "COUNTIF(A:A,X)",
        "MATCH(X,C:C,0)", "COUNT(R)", "ROWS(CHOOSE(X,A1,A1:A2))", "SUM(LARGE(R,{1,2}))", "AND(X=Y,Y=Z)", "X=Y", "X&\"\"", "SUM(FILTER(R,R>=X,0))", "SUM(UNIQUE(R))", "REDUCE(0,R,LAMBDA(a,x,a+x/3))", "NPV(0.1,R)", "PRODUCT(R)", "SUMSQ(R)",
        "SUBTOTAL(9,R)", "AGGREGATE(16,6,R,0.5)", "INDEX(LINEST(R,Q),1,1)", "TREND(R,Q,X)", "SUM(FREQUENCY(R,X))", "QUOTIENT(X,Y)", "FLOOR(X,0.1)", "ABS(X)", "-X", "X%", "TRUNC(X/Y)", "EXP(X)",
    ];
    static readonly string[] Lists = ["R*1", "SORT(R)", "FILTER(R,R>=X,0)", "SEQUENCE(X)", "UNIQUE(R)", "OFFSET(A1,0,0,X,1)", "TRANSPOSE(LINEST(R,Q))", "R^(1/3)", "IF(X-Y=0,A1:A2,A1:A3)", "TAKE(R,X)", "R-X", "RANK(R,R)", "MMULT(R*1,X)"];

    /// <summary>A cell's value in full, whether its last figure may be another in Excel (~), and whether it is for use.</summary>
    static string Shown(Book b, int row, int col)
    {
        var v = b.S.GetValue(row, col);
        if (v.IsEmpty) return "";
        bool isSlight = b.S.ColOrNull(col) is { Flags: { } flags } && (flags[row] & (byte)CellFlags.Slight) != 0;
        string text = v.Kind == ValueKind.Number ? v.Number.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : Book.Show(v);
        return $"{text}{(isSlight ? " ~" : "")} {(b.S.IsUsable(row, col) ? "use" : "view")}";
    }

    static void HoweverItCameAbout()
    {
        int more = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_MORE"), out int asked) && asked > 0 ? asked : 1;
        int skip = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_SKIP"), out int passed) ? passed : 0;
        int only = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_SEED"), out int one) ? one : 0;
        int doubted = 0, usable = 0, slight = 0;
        var faults = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(only != 0 ? only : skip + 1, only != 0 ? only + 1 : skip + 400 * more + 1, seed =>
        {
            var dice = new Random(seed);
            var cells = new SortedDictionary<(int Col, int Row), string>();
            var b = new Book();
            string log = "";
            void Put(int col, int row, string? content)
            {
                if (content == null) { cells.Remove((col, row)); b.S.Clear(row, col); }
                else { cells[(col, row)] = content; Into(b, col, row, content); }
                log += $" {(char)('A' + col)}{row + 1}={content}";
            }
            for (int row = 0; row < 8; row++) for (int col = 0; col < 2; col++) Put(col, row, Numbers[dice.Next(Numbers.Length)]);
            for (int row = 0; row < 8; row++) for (int col = 2; col < 4; col++) Put(col, row, Formula(dice, col, row));
            foreach (int col in (int[])[5, 7]) Put(col, 0, Formula(dice, col, 0));
            for (int step = 0; step <= 10; step++)
            {
                if (step > 0)
                {
                    log += " |";
                    for (int k = dice.Next(1, 4); k > 0; k--)
                    {
                        int col = dice.Next(4), row = dice.Next(8);
                        if (dice.Next(9) == 0) { col = dice.Next(2) == 0 ? 5 : 7; row = 0; }
                        Put(col, row, dice.Next(12) == 0 && col < 4 ? null : col < 2 ? Numbers[dice.Next(Numbers.Length)] : Formula(dice, col, row));
                    }
                    if (dice.Next(6) == 0)
                    {
                        // A row put in and taken out again.
                        int at = dice.Next(9);
                        log += $" (row {at + 1} and back)";
                        b.W.InsertRows(b.S, at, 1); b.Calc(); b.W.DeleteRows(b.S, at, 1);
                        // Which rows are hidden is told again after that, as the page does.
                        b.S.SetHiddenRows([], false);
                    }
                }
                b.Calc();
                var fresh = new Book();
                foreach (var ((col, row), content) in cells.Reverse()) Into(fresh, col, row, content);
                fresh.Calc();
                for (int col = 0; col < 9; col++)
                    for (int row = 0; row < 40; row++)
                    {
                        string now = Shown(b, row, col), anew = Shown(fresh, row, col);
                        if (now == anew) { if (now.EndsWith("view")) Interlocked.Increment(ref doubted); else if (now.Length > 0) Interlocked.Increment(ref usable); if (now.Contains('~')) Interlocked.Increment(ref slight); continue; }
                        faults.Add($"seed {seed}, step {step}, {(char)('A' + col)}{row + 1}: {now}, made anew {anew};{log}");
                        return;
                    }
            }
        });
        T.Note($"{usable} cells for use, {doubted} for viewing only, {slight} hold a number whose last figure may be another in Excel.");
        T.True(faults.IsEmpty, $"{faults.Count} worksheets: {string.Join("\n    ", faults.OrderBy(f => f.Length).Take(3))}");
        T.True(only != 0 || doubted > 2000 && usable > 20000 && slight > 5000, "every kind of cell came up");

        static void Into(Book b, int col, int row, string content)
        {
            if (content[0] == '=') b.S.SetFormula(row, col, content); else b.S.SetNumber(row, col, double.Parse(content, System.Globalization.CultureInfo.InvariantCulture));
        }

        // Cells further up in C and D, and what the numbers' columns hold: no formula goes round. The lists in F and H read the columns before them.
        static string Formula(Random dice, int col, int row)
        {
            string Cell()
            {
                int c = dice.Next(4) == 0 && col > 5 ? 5 : dice.Next(col > 3 ? 4 : row == 0 ? 2 : col + 1);
                return $"{(char)('A' + c)}{dice.Next(c < 2 || col > 3 ? 8 : row) + 1}";
            }
            string Range(int rows, int from)
            {
                int c = dice.Next(4) == 0 && col > 5 ? 5 : dice.Next(col > 3 ? 4 : row < rows ? 2 : col + 1);
                int last = c < 2 || col > 3 ? 8 : row, first = Math.Min(from, last - rows);
                return $"{(char)('A' + c)}{first + 1}:{(char)('A' + c)}{first + rows}";
            }
            string kind = col > 3 ? Lists[dice.Next(Lists.Length)] : Kinds[dice.Next(Kinds.Length)];
            // No whole column that the formula stands in or that reads it.
            kind = kind.Replace("C:C", "B:B");
            int height = dice.Next(2, 7), start = dice.Next(0, 6);
            var made = new System.Text.StringBuilder("=");
            for (int i = 0; i < kind.Length; i++)
            {
                char ch = kind[i];
                bool alone = (i == 0 || !char.IsLetterOrDigit(kind[i - 1]) && kind[i - 1] != '$') && (i + 1 == kind.Length || !char.IsLetterOrDigit(kind[i + 1]) && kind[i + 1] is not ('(' or ':' or '.'));
                made.Append(alone && (ch is 'X' or 'Y' or 'Z') ? Cell() : alone && (ch is 'R' or 'Q') ? Range(height, start) : ch.ToString());
            }
            return made.ToString();
        }
    }
    /// <summary>What the test of the short way asks in every row: R is the calculated column, Q and P typed ones, X the calculated number of the row, Y a typed one.</summary>
    static readonly string[] Conditional =
    [
        "COUNTIF(R,X)", "COUNTIF(R,\">\"&X)", "COUNTIF(R,\">=\"&X)", "COUNTIF(R,\"<\"&X)", "COUNTIF(R,\"<=\"&X)", "COUNTIF(R,\"<>\"&X)", "COUNTIF(R,Y)", "COUNTIF(R,\">\"&Y)", "COUNTIF(R,\"<>\"&Y)", "COUNTIF(D:D,\"<>\"&X)",
        "COUNTIF(D:D,\"<>\"&X)-COUNTIF(R,\"<>\"&X)", "SUMIF(R,X,Q)", "SUMIF(R,\">=\"&X,Q)", "SUMIF(R,\"<\"&X,Q)", "SUMIF(R,\"<>\"&X,Q)", "SUMIF(R,\">\"&X)", "SUMIF(Q,\">\"&Y,R)", "SUMIF(R,\">\"&Y,Q)", "AVERAGEIF(R,\">\"&X,Q)",
        "AVERAGEIF(R,X,Q)", "AVERAGEIF(Q,Y,R)", "AVERAGEIF(R,\"<=\"&X,P)", "COUNTIFS(R,\">=\"&X,P,\"<1.5\")", "COUNTIFS(R,\"<>\"&X,P,\"<>1.1\")", "COUNTIFS(D:D,\"<>\"&X,C:C,\"<>1.1\")-COUNTIFS(R,\"<>\"&X,P,\"<>1.1\")",
        "COUNTIFS(R,X,P,\">0.5\")", "COUNTIFS(R,\">\"&X,R,\"<\"&X+1)", "SUMIFS(Q,R,\">=\"&X,P,\"<1.5\")", "SUMIFS(Q,R,\">=\"&Y,P,\"<1.5\")", "SUMIFS(R,P,\"<1.5\",R,\">\"&X)", "SUMIFS(Q,P,\"<1.5\",Q,\">\"&Y)", "AVERAGEIFS(Q,R,\">=\"&X,P,\"<1.5\")",
        "AVERAGEIFS(Q,R,\"<=\"&X,R,\">\"&X/2)", "MAXIFS(Q,R,\"<=\"&X)", "MINIFS(Q,R,\">\"&X)", "MAXIFS(R,R,\"<\"&X)", "MINIFS(Q,R,X)", "SUMIF(R,\">\"&X,Q)-SUMIF(R,\">=\"&X,Q)", "SUMIF(R,\">\"&X,Q)/COUNTIF(R,\">\"&X)", "SUMIF(R,\"<\"&X,Q)+AVERAGEIF(R,\"<\"&X,Q)",
        "SUMIF(R,\"x*\",Q)", "COUNTIFS(R,\"x\",P,\"<1.5\")", "SUM(SUMIF(R,\">\"&R,Q))", "LN(1+SUMIF(R,\">=\"&X,Q))", "IF(COUNTIF(R,X)>1,\"tie\",X)", "RANK(X,R)", "PERCENTRANK(R,X)", "MATCH(X,R,0)", "XLOOKUP(X,R,Q,-1,-1)",
    ];
    static readonly string[] Comparing =
    [
        "SUMPRODUCT((R>=X)*(P<1.5))", "SUMPRODUCT(--(R<>X))", "SUMPRODUCT((R>X)*R)", "SUMPRODUCT((R=X)*Q)", "SUMPRODUCT((R>X)*(R<=X+0.3)*Q)", "SUM(IF(R>X,Q,0))", "SUM(IF(R<X,Q))", "SUM(IF(X<=R,Q,0))", "SUM((X>R)*Q)", "SUM(IF(R=X,Q,0))",
        "SUM(IF(R>Y,Q,0))", "SUM(IF(R>0.7,Q,0))", "SUM(IF(Y>=R,Q,0))", "COUNT(IF(X>=R,1))", "MAX(IF(R<=X,Q))", "AVERAGE(IF(R>X,R))", "AVERAGE(IF(R>X,Q))", "IF(X=\"\",\"\",SUMPRODUCT((R>=X)*(P<1.5)))", "IF(X>1,SUM(IF(R>X,Q,0)),0)", "IF(X=Y,0,SUM(--(R>X)))",
        "SUM(IF(R>X,IF(P<1.5,Q,0),0))", "SUM(IF((R>X)*(P>1),Q,0))", "SUM(IF(R>X,IF(R<Y,1,2),3))", "X*SUM(--(R>X))", "SUM(--(R>X))/COUNT(R)", "RANK(X,R)+SUM(--(R=X))", "INDEX(Q,SUM(--(R>X))+1)", "LARGE(IF(R>=X,Q,0),1)", "MEDIAN(IF(R>=X,Q,\"\"))",
        "STDEV.S(IF(R>=X,Q,0))", "SUM(FILTER(Q,R>X,0))", "SUM(FILTER(R,R>X,0))", "LET(t,R>X,SUM(t*Q))", "SUM(IF(R>AVERAGE(R),1,0))", "SUM(IF(R>X/2,1,0))", "SUM(IF(ROUND(R,6)>X,1,0))", "SUM(IF(R>X,Q,0))-SUM(IF(R>=X,Q,0))", "SUM(IF(R>X,Q,0))=SUM(IF(R>=X,Q,0))",
        "IF(SUM(--(R>X))=0,\"top\",X)", "IFERROR(1/SUM(--(R>X)),0)", "1/SUM(--(R>X))", "SUM(BYROW(R,LAMBDA(v,--(v>X))))", "SUM(MAP(Q,LAMBDA(v,SUM(--(R>v)))))", "ROUND(SUM(IF(R>X,Q,0)),1)", "INT(SUM(IF(R>X,Q,0)))", "SUM(IF(R>X,STDEV.S(Q),0))",
        "XLOOKUP(TRUE,R>X,Q,-1)", "MATCH(TRUE,R>X,0)", "SUM(IF(D:D>X,1,0))", "AND(R>=X/2)", "OR(R>X)", "IF(X>Y,SUM(--(R>X)),SUM(--(R>Y)))", "IF(AND(X>0,X<5),SUM(--(R>X)),0)", "SUM(--(R>X))&\" of \"&COUNT(R)", "OFFSET(A1,SUM(--(R>X)),0)", "CHOOSE(1+SUM(--(R>X))/9,X,Y,3)",
        "SUM(IF(R>=X,X,0))", "SUM(IF(ISNUMBER(R),IF(R>X,1,0),0))", "SUM(IFERROR((R>X)*Q,0))", "MOD(SUM(IF(R>X,Q,0)),1)", "SUM((R>X)-(R>=X))", "IF(R>X,1,0)", "SUM(TAKE(IF(R>X,Q,0),5))", "(X>Y)*SUM(--(R>X))", "IF(X>\"a\",1,SUM(--(R>X)))",
    ];
    static readonly string[] Calculated =
    [
        "=SUM(A#:C#)", "=AVERAGE(A#:C#)", "=STDEV.S(A#:C#)", "=A#/3", "=(A#+B#)/7", "=A#^(1/3)", "=LN(A#+1)", "=A#-B#", "=A#*1.1", "=SUM(C#,B#,A#)", "=A#+B#+C#", "=AVERAGE(C#,B#,A#)", "=(A#+B#+C#)/3", "=EXP(LN(A#))", "=SQRT(A#)*SQRT(A#)", "=IF(A#>B#,A#/3,B#/3)", "=A#",
    ];

    /// <summary>
    /// What is kept of long columns, which rows pass a test and how a comparison between a column and a number comes out, is a shorter way to the same answer and
    /// the same mark as going through every cell in every look. The numbers have one decimal, so that many of those calculated from them are equal, or equal
    /// but for the last figure, some of them only in one look.
    /// </summary>
    static void ShortWay()
    {
        int more = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_MORE"), out int asked) && asked > 0 ? asked : 1;
        int skip = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_SKIP"), out int passed) ? passed : 0;
        int sheets = 300 * more;
        var ways = new List<(string Where, string Shown)>[2][];
        for (int way = 0; way < 2; way++)
        {
            if (way == 0) RangeCache.KeepNothing(); else RangeCache.KeepAlways(true);
            try
            {
                var found = ways[way] = new List<(string, string)>[sheets];
                Parallel.For(0, sheets, i => found[i] = OfSheet(skip + i + 1));
            }
            finally { RangeCache.KeepAlways(false); }
        }
        int usable = 0, doubted = 0, slight = 0, faults = 0;
        var told = new List<string>();
        for (int i = 0; i < sheets; i++)
            for (int k = 0; k < ways[0][i].Count; k++)
            {
                var (one, two) = (ways[0][i][k], ways[1][i][k]);
                if (one.Shown.EndsWith("view")) doubted++; else usable++;
                if (one.Shown.Contains('~')) slight++;
                if (one == two) continue;
                faults++;
                if (told.Count < 5) told.Add($"seed {skip + i + 1}, {one.Where}: {one.Shown}; by the short way {two.Shown}");
            }
        T.Note($"{usable} cells for use, {doubted} for viewing only, {slight} hold a number whose last figure may be another in Excel.");
        T.True(faults == 0, $"{faults} cells: {string.Join("\n    ", told)}");
        T.True(usable > 20000 * more && doubted > 5000 * more && slight > 2000 * more, "every kind of cell came up");

        static List<(string, string)> OfSheet(int seed)
        {
            var dice = new Random(seed);
            int rows = dice.Next(6, 30), values = dice.Next(3, 25);
            var b = new Book();
            string Typed() => (dice.Next(1, values) / 10.0).ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            for (int r = 0; r < rows; r++) for (int c = 0; c < 3; c++) Put(c, r, Typed());
            string[] kinds = [Calculated[dice.Next(Calculated.Length)], Calculated[dice.Next(Calculated.Length)]];
            bool odd = dice.Next(3) == 0;
            for (int r = 0; r < rows; r++) Put(3, r, Fourth(r));
            var formulas = new string[7];
            for (int c = 0; c < 7; c++)
            {
                string kind = c % 2 == 0 ? Conditional[dice.Next(Conditional.Length)] : Comparing[dice.Next(Comparing.Length)];
                bool ordinary = dice.Next(4) == 0 && (c % 2 == 0 || kind.StartsWith("SUMPRODUCT", StringComparison.Ordinal));
                // A list goes into one row alone, as nothing stands to its right or below it there.
                bool list = kind == "IF(R>X,1,0)";
                formulas[c] = kind;
                for (int r = 0; r < rows; r++)
                    if (!list || r == rows - 1)
                    {
                        b.S.SetFormula(r, 4 + c, "=" + Named(kind, r + 1), ordinary ? FormulaKind.Ordinary : FormulaKind.Dynamic);
                    }
            }
            var shown = new List<(string, string)>();
            for (int step = 0; step < 4; step++)
            {
                if (step > 0)
                {
                    int r = dice.Next(rows);
                    if (dice.Next(3) == 0) Put(3, r, Fourth(r)); else Put(dice.Next(3), r, Typed());
                }
                b.Calc();
                for (int c = 3; c < 11; c++)
                    for (int r = 0; r < 2 * rows; r++)
                        if (Shown(b, r, c) is { Length: > 0 } text) shown.Add(($"step {step}, {(char)('A' + c)}{r + 1} {(c == 3 ? "" : formulas[c - 4])}", text));
            }
            return shown;

            string Fourth(int r) => odd && dice.Next(8) == 0 ? dice.Next(6) switch { 0 => "x", 1 => "TRUE", 2 => "", 3 => Typed(), 4 => "0.5", _ => dice.Next(4) == 0 ? "#N/A" : "y" } : kinds[dice.Next(5) == 0 ? 1 : 0].Replace("#", $"{r + 1}");

            void Put(int col, int row, string content)
            {
                if (content.Length == 0) b.S.Clear(row, col);
                else if (content[0] == '=') b.S.SetFormula(row, col, content);
                else if (content == "TRUE") b.S.SetValue(row, col, Value.Bool(true));
                else if (content[0] == '#') b.S.SetValue(row, col, Value.Err(ErrorCode.NA));
                else if (char.IsLetter(content[0])) b.S.SetText(row, col, content);
                else b.S.SetNumber(row, col, double.Parse(content, System.Globalization.CultureInfo.InvariantCulture));
            }

            string Named(string kind, int row)
            {
                var made = new System.Text.StringBuilder();
                for (int i = 0; i < kind.Length; i++)
                {
                    bool alone = (i == 0 || !char.IsLetterOrDigit(kind[i - 1]) && kind[i - 1] != '.') && (i + 1 == kind.Length || !char.IsLetterOrDigit(kind[i + 1]) && kind[i + 1] != '(');
                    made.Append(!alone ? kind[i].ToString() : kind[i] switch
                    {
                        'R' => $"D$1:D${rows}", 'Q' => $"B$1:B${rows}", 'P' => $"C$1:C${rows}", 'X' => $"D{row}", 'Y' => $"A{row}", _ => kind[i].ToString(),
                    });
                }
                return made.ToString();
            }
        }
    }

    /// <summary>
    /// In recorded formulas each whole number in turn is replaced by a cell. With numbers a unit or two of the last figure beside it in the cell some
    /// answers jump. There, and only there, the answer is for viewing only when a formula has given the cell its whole number. Left out are the ends
    /// of the range of a distribution, where Excel may have an error instead of the right number, and the last figures of a text.
    /// </summary>
    static void EveryPlace()
    {
        int more = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_MORE"), out int asked) && asked > 0 ? asked : 1;
        int jumps = 0, firm = 0, selected = 0;
        var missed = new System.Collections.Concurrent.ConcurrentBag<string>();
        var needless = new System.Collections.Concurrent.ConcurrentBag<string>();
        var seen = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        foreach (var section in HandedOnTests.Read(Path.Combine(AppContext.BaseDirectory, "excel-stored-as.txt")))
        {
            var cases = section.Cases.Where(parts => parts[0] != "-").ToList();
            Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, cases.Count, 250), range =>
            {
                var (book, sheet) = HandedOnTests.Fresh(section);
                for (int i = range.Item1; i < range.Item2; i++)
                {
                    var kind = cases[i][0] == "ordinary" ? FormulaKind.Ordinary : FormulaKind.Dynamic;
                    foreach (var (at, length, number, place) in WholeNumbers(cases[i][1]))
                    {
                        if (seen.AddOrUpdate(place + "|" + number, 1, (_, n) => n + 1) > 4 * more) continue;
                        string formula = cases[i][1][..at] + "$ZZ$1" + cases[i][1][(at + length)..];
                        double unit = Math.BitIncrement(number) - number, less = number - Math.BitDecrement(number);
                        string? here = With(number, out bool usable);
                        if (here == null || !usable) continue;
                        bool jump = false, coarse = false;
                        foreach (double x in (double[])[number - less, number + unit, number - 2 * less, number + 2 * unit]) jump |= !Alike(here, With(x, out _));
                        foreach (double x in (double[])[number * (1 - 1e-12), number * (1 + 1e-12)]) coarse |= !Alike(here, With(x, out _));
                        sheet.SetFormula(0, 701, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"=INDEX(LINEST({{{number},{2 * number},{3 * number}}},{{1,2,3}}),1,1)"));
                        HandedOnTests.Enter(book, sheet, formula, kind);
                        bool forUse = HandedOnTests.Usable(sheet);
                        string now = Shown();
                        HandedOnTests.TakeOut(book, sheet);
                        string what = $"{place}: ={formula} with {number}: {now}";
                        if (now != here) missed.Add(what + ", not " + here);
                        else if (jump) { Interlocked.Increment(ref jumps); if (forUse && place is not ("BETA.DIST,5" or "BETA.DIST,6" or "IMPOWER,2")) missed.Add(what); }
                        else if (!coarse)
                        {
                            // COUNT, text or an @ outside the selection can conceal a change of
                            // observation. Require independent evidence: expose the selector itself
                            // and verify that adjacent literal inputs really change its result.
                            if (!forUse && SelectionChanges()) Interlocked.Increment(ref selected);
                            else { Interlocked.Increment(ref firm); if (!forUse) needless.Add(what); }
                        }

                        bool SelectionChanges()
                        {
                            string name = place[..place.IndexOf(',')];
                            if (name is not ("CHOOSEROWS" or "CHOOSECOLS" or "OFFSET" or "SWITCH" or "CHOOSE" or "LOOKUP" or "XLOOKUP" or "VLOOKUP" or "HLOOKUP" or "TAKE" or "DROP")) return false;
                            int start = formula.LastIndexOf(name + "(", at, StringComparison.Ordinal);
                            if (start < 0) return false;
                            int depth = 1, end = at;
                            while (end < formula.Length && depth > 0)
                            {
                                char ch = formula[end++];
                                if (ch == '(') depth++;
                                if (ch == ')') depth--;
                                if (ch == '"') { int quote = formula.IndexOf('"', end); if (quote < 0) return false; end = quote + 1; }
                            }
                            if (depth != 0 || start == 0 && end == formula.Length) return false;
                            formula = formula[start..end];
                            var original = kind;
                            kind = FormulaKind.Dynamic;
                            string? direct = With(number, out _);
                            bool changed = direct != With(number - less, out _) || direct != With(number + unit, out _)
                                || direct != With(number * (1 - 1e-12), out _) || direct != With(number * (1 + 1e-12), out _);
                            kind = original;
                            return changed;
                        }

                        string? With(double x, out bool isUsable)
                        {
                            sheet.SetNumber(0, 701, x);
                            HandedOnTests.Enter(book, sheet, formula, kind);
                            isUsable = HandedOnTests.Usable(sheet);
                            string shown = Shown();
                            HandedOnTests.TakeOut(book, sheet);
                            return shown;
                        }
                    }
                }

                string Shown()
                {
                    var (rows, cols) = sheet.GetSpillSize(HandedOnTests.Row, HandedOnTests.Col) ?? (1, 1);
                    var text = new System.Text.StringBuilder($"{rows}x{cols}");
                    for (int r = 0; r < Math.Min(rows, 40); r++)
                        for (int c = 0; c < Math.Min(cols, 40); c++)
                        {
                            var v = sheet.GetValue(HandedOnTests.Row + r, HandedOnTests.Col + c);
                            text.Append(' ').Append(v.Kind == ValueKind.Number ? v.Number.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : v.IsText ? "\"" + v.Text.Replace(' ', '_') + "\"" : Book.Show(v).Replace(' ', '_'));
                        }
                    return text.ToString();
                }
            });
        }
        T.Note($"{jumps} places where a hair changes the answer, {selected} where it changes the selection alone, {firm} where it does neither.");
        static string ByPlace(IEnumerable<string> list) => string.Join("\n    ", list.GroupBy(x => x[..x.IndexOf(':')]).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} x {g.OrderBy(x => x.Length).First()}").Take(60));
        T.True(missed.IsEmpty, $"{missed.Count} answers are for use though a hair changes them:\n    {ByPlace(missed)}");
        T.True(needless.IsEmpty, $"{needless.Count} answers are not for use though nothing changes them:\n    {ByPlace(needless)}");

        // Numbers as near to each other as the hair makes a function that has no steps.
        static bool Alike(string a, string? b)
        {
            if (a == b) return true;
            string[] x = a.Split(' '), y = b!.Split(' ');
            if (x.Length != y.Length || x[0] != y[0]) return false;
            for (int i = 1; i < x.Length; i++)
            {
                if (x[i] == y[i]) continue;
                if (!double.TryParse(x[i], System.Globalization.CultureInfo.InvariantCulture, out double p) || !double.TryParse(y[i], System.Globalization.CultureInfo.InvariantCulture, out double q)) return false;
                if (Math.Abs(p - q) > 1e-6 * Math.Max(1, Math.Abs(p))) return false;
            }
            return true;
        }
    }

    /// <summary>The whole numbers from 1 on that a formula holds as values of their own, with the function and the place they stand in.</summary>
    static IEnumerable<(int At, int Length, double Number, string Place)> WholeNumbers(string formula)
    {
        var calls = new Stack<(string Name, int Argument)>();
        calls.Push(("", 0));
        int depth = 0;
        for (int i = 0; i < formula.Length; i++)
        {
            char ch = formula[i];
            if (ch is '"' or '\'') { i = formula.IndexOf(ch, i + 1); if (i < 0) yield break; continue; }
            if (ch == '{') { depth++; continue; }
            if (ch == '}') { depth--; continue; }
            if (depth > 0) continue;
            if (ch == '(')
            {
                int from = i;
                while (from > 0 && (char.IsLetterOrDigit(formula[from - 1]) || formula[from - 1] is '.' or '_')) from--;
                calls.Push((formula[from..i], 0));
            }
            else if (ch == ')') { if (calls.Count > 1) calls.Pop(); }
            else if (ch == ',') { var (name, argument) = calls.Pop(); calls.Push((name, argument + 1)); }
            else if (char.IsAsciiDigit(ch) && (i == 0 || formula[i - 1] is '(' or ',' or '+' or '-' or '*' or '/' or '^' or '&' or '=' or '<' or '>' or ' '))
            {
                int end = i;
                while (end < formula.Length && char.IsAsciiDigit(formula[end])) end++;
                if (end < formula.Length && (char.IsLetter(formula[end]) || formula[end] is '.' or ':' or '!' or '_' or '(')) { i = end; continue; }
                if (end - i <= 7 && double.Parse(formula[i..end]) is var number and >= 1) yield return (i, end - i, number, $"{calls.Peek().Name},{calls.Peek().Argument + 1}");
                i = end - 1;
            }
        }
    }
    /// <summary>
    /// Each of these is a 3 here, or next to it, by one calculation whose last figure in Excel nobody knows: it may lie some units away (Leeway). Every use of it, and
    /// of two of them, is worked out with the numbers that may stand in their places. Where that gives more than one answer, the formula's own must be for viewing only.
    /// Where it gives one, it stays for use: also for numbers further away, ten times as far where a difference is asked about and 1E-12 of the number where a function cuts it at once.
    /// </summary>
    static void Pairs()
    {
        var b = Cells();
        for (int i = 0; i < 5; i++) b.S.SetNumber(i, 11, i + 1);                 // L1:L5
        for (int i = 0; i < 5; i++) b.S.SetNumber(i, 12, 2 * (i + 1) + 0.1);     // M1:M5
        for (int i = 0; i < 5; i++) b.S.SetNumber(i, 13, 3 * i + 0.3);           // N1:N5
        string[] threes =
        [
            "27^(1/3)", "81^(1/4)", "243^0.2", "SLOPE(N1:N5,L1:L5)", "STDEV.S(1,4,7)", "STDEV.S(0.1,3.1,6.1)", "GEOMEAN(3,3,3)", "HARMEAN(3,3,3)", "GEOMEAN(1,3,9)", "HARMEAN(2,3,6)", "FORECAST(1.9,N1:N5,L1:L5)",
            "EXP(R1)", "LN(R2)", "LOG(1000,10)", "TAN(R3)", "LOG10(1000)", "SINH(R4)",
        ];
        const double cut = 1E4, difference = 20, number = 0;                       // how far away the answer has to be the same, in units, if it is to be for use; 0: as far as the number may lie
        (string, double)[] uses =
        [
            ("IF(X-Y=0,1,2)", difference), ("SIGN(X-Y)", cut), ("OFFSET(A1,X-Y+1,0)", cut), ("DELTA(X,Y)", cut), ("IFERROR(MATCH(X,VSTACK(Y,5),0),0)", cut), ("ROUND((X-Y)*1E15,0)", difference), ("MOD(X,Y)", cut),
            ("IF((X-Y)*1E15>0.5,1,2)", difference), ("IF(X-Y,1,2)", difference), ("IF(X=Y,1,2)", number), ("IF(ABS(X-Y)<1E-16,1,2)", difference), ("SWITCH(X-Y,0,1,2)", difference), ("IF(X>Y,1,2)", number),
            ("INT((X-Y)*1E15)", difference), ("IF(X<>Y,1,2)", number), ("CHOOSE(X-Y+2,1,2,3)", cut), ("IFERROR(XLOOKUP(X,VSTACK(Y,5),{1;2}),0)", cut), ("IF(7*X-7*Y=0,1,2)", difference), ("COUNTIF(P1:P5,X-Y)", difference),
            ("IF(ROUND(X,9)=ROUND(Y,9),1,2)", number), ("OFFSET(A1,ROUND(X-Y,9)+1,0)", number), ("IF(X-Y>1E-9,1,2)", difference), ("INDEX(A1:A9,X)+Y*0", number), ("LARGE(A1:A9,ROUND(X,0))+(Y>1)", number),
        ];
        const int p = 14, q = 15, z = 16;                                          // the places O, P and Q: P1 is left empty, and is what COUNTIF finds its 0s in
        for (int i = 0; i < 5; i++) b.S.SetNumber(i, q, i);
        double[] far = [Math.Log(3), Math.Exp(3), Math.Atan(3), Math.Asinh(3)];
        for (int i = 0; i < far.Length; i++) b.S.SetNumber(i, 17, far[i]);        // R1:R4
        double unit = Math.BitIncrement(3.0) - 3;
        var values = new double[threes.Length];
        var (up, down) = (new int[threes.Length], new int[threes.Length]);         // how many units each may lie above and below
        for (int i = 0; i < threes.Length; i++)
        {
            values[i] = b.Eval("=" + threes[i]).Number;
            foreach (int look in new[] { EvalContext.FarUp, EvalContext.FarDown })
            {
                double off = (b.W.Calc.InLook(look, b.S, 99, 25).Number - values[i]) / unit;
                (up[i], down[i]) = (Math.Max(up[i], (int)Math.Round(off)), Math.Max(down[i], (int)Math.Round(-off)));
            }
        }
        T.True(Array.TrueForAll(up, n => n is > 0 and < 40) && Array.TrueForAll(down, n => n is > 0 and < 40), $"each may lie some units away: {string.Join(' ', up)}, {string.Join(' ', down)}");
        // Places within the stretch, and with a firm use some beyond it.
        static List<(double Off, bool Within)> Places(int down, int up, double firm)
        {
            var list = new List<(double, bool)>();
            foreach (int n in new[] { 0, -1, 1, -2, 2, -3, 3, -down / 2, up / 2, -down, up })
                if (n >= -down && n <= up && !list.Contains((n, true))) list.Add((n, true));
            if (firm > 0) foreach (double n in new[] { -firm / 2, firm / 2, -firm, firm, -10.0 * down, 10.0 * up }) list.Add((n, n >= -down && n <= up));
            return list;
        }
        int several = 0, one = 0;
        List<string> missed = [], needless = [];
        for (int i = 0; i < threes.Length; i++)
        {
            if (!(Math.Abs(values[i] - 3) <= 2 * unit)) { missed.Add($"{threes[i]} is {values[i]:R}"); continue; }
            // Beside each other, and beside a number typed in a cell that lies next to it or further away.
            for (int j = -6; j < threes.Length + 7; j++)
            {
                if (i == j || j == threes.Length) continue;
                bool typed = j < 0 || j > threes.Length;
                int away = j < 0 ? j : j - threes.Length;
                double y = typed ? values[i] + (Math.Abs(away) == 5 ? away * 100 : Math.Abs(away) == 6 ? away * 1E6 : away) * unit : values[j];
                foreach (var (use, firm) in uses)
                {
                    string cells = "=" + use.Replace("X", "$O$1").Replace("Y", "$Q$1").Replace("$O$1LOOKUP", "XLOOKUP");
                    string? answer = null;
                    int? side = null;
                    bool more = false, moreFurther = false;
                    foreach (var (offX, withinX) in Places(down[i], up[i], firm))
                    {
                        if (more) break;
                        var others = typed ? [(0, true)] : Places(down[j], up[j], firm);
                        // And where the two are the same.
                        double equal = Math.Round((values[i] - y) / unit + offX);
                        if (!typed && equal >= -down[j] && equal <= up[j]) others.Add((equal, true));
                        foreach (var (offY, withinY) in others)
                        {
                            if (more) break;
                            b.S.SetNumber(0, p, values[i] + offX * unit);
                            b.S.SetNumber(0, z, y + offY * unit);
                            var here = b.Eval(cells);
                            // The rest of a division is a number that follows the others; which of the two is the larger may be told by no answer.
                            string now = use == "MOD(X,Y)" && here.IsNumber ? here.Number.ToString("F12", System.Globalization.CultureInfo.InvariantCulture) : Book.Show(here);
                            int larger = Math.Sign(values[i] + offX * unit - y - offY * unit);
                            answer ??= now;
                            side ??= larger;
                            if (now != answer && withinX && withinY) more = true;
                            moreFurther |= now != answer || firm != number && larger != side;
                        }
                    }
                    b.S.SetNumber(0, z, y);
                    string formula = "=" + use.Replace("XLOOKUP", "\u0002LOOKUP").Replace("X", "\u0001").Replace("Y", typed ? "$Q$1" : threes[j]).Replace("\u0001", threes[i]).Replace("\u0002", "X");
                    var v = b.Eval(formula);
                    if (v.IsError) continue;
                    if (more) { several++; if (b.Usable("Z100")) missed.Add($"{formula}: {Book.Show(v)}{(typed ? $" beside {y:R}" : "")}"); }
                    else if (!moreFurther) { one++; if (!b.Usable("Z100")) needless.Add($"{formula}: {Book.Show(v)}{(typed ? $" beside {y:R}" : "")}"); }
                }
            }
        }
        T.Note($"{several} answers that may be another one in Excel, {one} that may not.");
        T.True(missed.Count == 0, $"{missed.Count} for use:\n    {string.Join("\n    ", missed.Take(40))}");
        T.True(needless.Count == 0, $"{needless.Count} for viewing only without need:\n    {string.Join("\n    ", needless.Take(40))}");
    }
}
