using System.Collections.Concurrent;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// Typed formulas in the form in which Excel stores them. Excel makes an ordinary formula of one that is typed, or an array formula,
/// by its text alone (excel-places.txt), and shows for it what that form gives: =COUNTA(Name) is 0 as an ordinary formula where
/// Name hands on an empty cell through IFERROR, and 1 as an array formula. So each formula is read here in Excel's form. The
/// ordinary ones are read as array formulas too, as a file of another program may hold them. What is given for use must be
/// Excel's answer in that form, in every cell that is filled; the answers for use are counted, and may not become fewer.
/// </summary>
static class StoredAsTests
{
    public static void All()
    {
        T.RunLong("each typed formula in the form in which Excel stores it, and the ordinary ones as array formulas too", () => Asked("excel-stored-as.txt", fewestForUse: 32768 - 2, mostOtherwise: 13719));
        T.RunLong("names that hand on cells, and names whose formulas use such names", () => Asked("excel-names.txt", fewestForUse: 5566, mostOtherwise: 3770));
        T.RunLong("the names that people give: a range, a range that grows, a rate, a total, a LAMBDA", () => Asked("excel-names-everyday.txt", fewestForUse: 1996, mostOtherwise: 94));
        T.RunLong("names that hand on cells, with other contents of the cells", () => Asked("excel-names-contents.txt", fewestForUse: 4526, mostOtherwise: 3387));
        T.RunLong("LET that ends in IF or CHOOSE with a list of tests", () => Asked("excel-let-lists.txt", fewestForUse: 10485, mostOtherwise: 5514));
        T.RunLong("LAMBDAs written into a formula, with their parameter in every kind of place", () => Asked("excel-lambda-forms.txt", fewestForUse: 4137, mostOtherwise: 154));
        T.RunLong("empty cells that a LAMBDA hands on to the function round MAP and its kin", () => Asked("excel-blank-cells.txt", fewestForUse: 533, mostOtherwise: 527));
        // These observations are from Windows. With a list of indices in LAMBDA, Mac Excel can
        // take just one. The 469 affected answers still match the Windows display and are now
        // for viewing only. Keep the same limit on missing or different displays.
        T.RunLong("several values that a LAMBDA hands to a lookup, an array function, LINEST or OFFSET", () => Asked("excel-named-lookups.txt", fewestForUse: 4982 - 469, mostOtherwise: 3395));
        T.RunLong("numbers a hair beside a whole number", () => Asked("excel-near-whole.txt", fewestForUse: 9884, mostOtherwise: 8));
        // 1,424 answers of the first list were for use and not Excel's before a choice by a last figure was held back.
        // The five SORT(VSTACK(2, …)) answers can exchange their observations even though both show 2 (WeighingTests.CloseNeighbours).
        T.RunLong("totals, roots and slopes that are whole but for their last figure, where a function cuts them or looks for them", () => Asked("excel-whole-steps.txt", fewestForUse: 2204, mostOtherwise: 1499, asArrays: false));
        T.RunLong("numbers that are the same whichever way they are worked out, in the same places", () => Asked("excel-whole-numbers.txt", fewestForUse: 1837, mostOtherwise: 4, asArrays: false));
        T.RunLong("the least count whose chance reaches a limit, with limits on a step and between two", () => Asked("excel-binomial-steps.txt", fewestForUse: 615, mostOtherwise: 210, asArrays: false));
        T.Run("names spelt the same that a worksheet and the workbook have, inside other names", () => Asked("excel-names-scopes.txt", fewestForUse: 1097, mostOtherwise: 11));
        T.RunLong("INDEX of cells, single values and lists, with the subscripts 0, 1 and none", () => Asked("excel-index.txt", fewestForUse: 4019, mostOtherwise: 432));
        T.RunLong("COUNTIF and others that need cells, given a list", () => Asked("excel-cells-of-lists.txt", fewestForUse: 787, mostOtherwise: 912));
        T.RunLong("an error in one place and a list, or three cells, in another", () => Asked("excel-errors-and-lists.txt", fewestForUse: 144, mostOtherwise: 239));
        T.RunLong("formulas with parts taken out, put in or doubled", () => Asked("excel-damaged.txt", fewestForUse: 4329, mostOtherwise: 794));
        T.RunLong("ROW and COLUMN inside functions that work through arrays, and in old array formulas", () => Asked("excel-row-in-arrays.txt", fewestForUse: 2838, mostOtherwise: 233));
        T.RunLong("a list of one value in every place of every function", () => Asked("excel-list-of-one.txt", fewestForUse: 3051, mostOtherwise: 46, asArrays: false));
        T.RunLong("formulas inside others", () => Asked("excel-inside-others.txt", fewestForUse: 2961 - 1, mostOtherwise: 916, asArrays: false));
        T.Run("nothing for use where Excel for Windows and Excel for Mac have two answers", TwoAnswers);
        T.Run("nothing for use in any cell of the arrays that Excel for Mac fills otherwise", MacDiffers);
        T.RunLong("the same from a file with either Excel's result, and nothing that reads them", MacDiffersInFiles);
    }

    const string Rest = "nothing is left over: Excel shows the last figure of the total";

    /// <summary>Answers for use that are not Excel's, by their reason.</summary>
    internal static readonly Dictionary<string, string> Differ = new()
    {
        ["FV(0.0000000001,@AY1:AY9,-100,-500,1)"] = "Excel loses figures to a rate close to nothing",
        ["FV(0.0000000001,10,@AY1:AY9,-500,1)"] = "Excel loses figures to a rate close to nothing",
        ["RATE(@AY1:AY9,-100,500,300,1,0.5)"] = "a rate of nothing: Excel shows how far off its search ended",
        ["LINEST(A1:A5,L1:L5,@AY1:AY9,FALSE)"] = "a slope of nothing: Excel shows what the rounding leaves",
        ["LINEST(A1:A5,L1:L5,@AY1:AY9,TRUE)"] = "a slope of nothing: Excel shows what the rounding leaves",
        // A list of one value in every place (excel-list-of-one.txt).
        ["STDEV.S({0.1},0.1,0.1)"] = "the spread of numbers that are the same: Excel shows what the rounding leaves",
        ["STDEV.S(0.1,{0.1},0.1)"] = "the spread of numbers that are the same: Excel shows what the rounding leaves",
        ["STDEV.S(0.1,0.1,{0.1})"] = "the spread of numbers that are the same: Excel shows what the rounding leaves",
        // The damaged formulas (excel-damaged.txt).
        ["EFFECT(0.05,1000000000)"] = "Excel loses figures over very many periods",
        ["EFFECT(0.0+5,10000000000)"] = "Excel loses figures over very many periods",
        ["DDB(2400,300,1000000,50000)"] = "Excel loses figures over very many periods",
        ["PV(0.00000001,10,-100,1000)"] = "Excel loses figures to a rate close to nothing",
        ["NPER(0.12/12,-101000,IF(TRUE,,5),1)"] = "a millionth part of a period: Excel keeps nine figures of it",
        ["IPMT(0.1,1,3,00,1)"] = "no interest on nothing: Excel shows what the rounding leaves",
        ["""IMSUM("0.1+0.2i","0.3-0.7i",".4+0.5i")"""] = "the numbers cancel out as they are written: Excel shows what the binary fractions nearest to them leave",
        ["""CONCAT(IMPOWER("1+i",{2,3}))"""] = "a whole power is multiplied out: Excel goes by the angle, and shows what the rounding leaves",
        ["""CONCAT(IMCSC({"1+i","i"}))"""] = "the last of fifteen figures",
        ["""IMSEC("1.5707963267907963267949")"""] = "next to a quarter turn: Excel keeps eight figures of the cosine",
        ["-COS(PI()/2)"] = "next to a quarter turn: Excel keeps two figures of the cosine",
        ["XIRR({-70000,12000,80000},{448,39508,39751},INDEX(A1:B3,{1,2},1))"] = "a rate found by a search: Excel ends it earlier",
        // Totals that are whole but for their last figure (excel-whole-steps.txt).
        ["MOD((AVERAGE(1.1,1.3,0.6)*3),1)"] = Rest, ["MOD((AVERAGE(1.1,1.3,0.6)*3),3)"] = Rest,
        ["MOD(SUM(1.1,1.3,0.6),1)"] = Rest, ["MOD(SUM(1.1,1.3,0.6),3)"] = Rest,
        ["MOD(9,SUM(0.7,1.4,0.9))"] = Rest, ["MOD(9,SUM(H1:H3))"] = Rest, ["MOD(9,SUMPRODUCT(H1:H3))"] = Rest,
        ["""MOD(9,SUMIF(N1:N3,"<>z",H1:H3))"""] = Rest,
        // Where the formula stood.
        ["COLUMN()"] = "the column of another cell",
    };

    /// <summary>
    /// The formulas of one file. The counts are as they are now: the fewest answers for use, and the most answers for viewing only, or
    /// not calculated, where Excel has another. For some files Excel was not asked what the ordinary formulas give as array formulas.
    /// </summary>
    static void Asked(string file, int fewestForUse, int mostOtherwise, bool asArrays = true)
    {
        int formulas = 0, usable = 0, viewed = 0, otherwise = 0, residueChecks = 0;
        var wrong = new ConcurrentBag<string>();
        var lines = new ConcurrentBag<string>();
        foreach (var section in HandedOnTests.Read(Path.Combine(AppContext.BaseDirectory, file)))
        {
            var cases = section.Cases.Where(parts => parts[0] != "-").ToList();
            formulas += cases.Count;
            Parallel.ForEach(Partitioner.Create(0, cases.Count, 250), range =>
            {
                var (book, sheet) = HandedOnTests.Fresh(section);
                for (int i = range.Item1; i < range.Item2; i++)
                {
                    string[] parts = cases[i];
                    bool ordinary = parts[0] == "ordinary", old = parts[0] == "old";
                    One(parts[1], ordinary ? FormulaKind.Ordinary : old ? FormulaKind.Fixed : FormulaKind.Dynamic, parts[2], old ? " (as an old array formula)" : "");
                    if (asArrays && ordinary && parts[^1] != "-") One(parts[1], FormulaKind.Dynamic, parts[^1], " (as an array formula)");
                }

                void One(string formula, FormulaKind kind, string there, string called)
                {
                    HandedOnTests.Enter(book, sheet, formula, kind);
                    bool forUse = HandedOnTests.Usable(sheet), same = HandedOnTests.Same(sheet, there, EdgeTests.Allowed(formula));
                    // This previously counted as an approved numerical improvement. Excel takes the
                    // IFERROR branch instead. Require a preview in both forms and count all other
                    // cases against their original lower bound below.
                    if (Inside(formula) == "YIELD(DATE(2011,1,25),DATE(2011,11,15),0.0575,95.04287,@AY1:AY9,2,0)")
                    {
                        if (forUse || !HandedOnTests.Same(sheet, "-1.46039429134389", 1e-12))
                            wrong.Add($"={formula}{called}: expected only a preview of the calculated root");
                    }
                    else if (file == "excel-whole-steps.txt" && formula is "SUM(0.1,0.1,0.1)-0.3=0" or
                        "(SUM(0.1,0.1,0.1)-0.3)=0" or "IF(SUM(0.1,0.1,0.1)-0.3=0,\"right\",\"wrong\")")
                    {
                        // The two ways to write the subtraction give different zero tests.
                        // Require each original display and withhold all three decisions.
                        if (!same || forUse) wrong.Add($"={formula}{called}: a subtraction residue selected a result");
                        Interlocked.Increment(ref residueChecks);
                    }
                    else if (forUse) Interlocked.Increment(ref usable); else Interlocked.Increment(ref same ? ref viewed : ref otherwise);
                    if (!same)
                    {
                        string what = $"={formula}{called}: Excel {there}, here {HandedOnTests.Shown(sheet)}";
                        lines.Add((forUse ? "use\t" : "view\t") + what);
                        if (forUse && !Differ.ContainsKey(Inside(formula))) wrong.Add(what);
                    }
                    HandedOnTests.TakeOut(book, sheet);
                }
            });
        }
        if (Environment.GetEnvironmentVariable("LIST_DIFFERENCES") is { Length: > 0 } wanted) File.WriteAllLines(wanted + "." + Path.GetFileName(file), lines.Order(StringComparer.Ordinal));
        T.Note($"{file}: {formulas} formulas; {usable} answers for use; for viewing only {viewed} as Excel has them and {otherwise} that are not, or are not calculated.");
        T.True(wrong.IsEmpty, $"{wrong.Count} answers for use are not Excel's: " + string.Join("; ", wrong.Order(StringComparer.Ordinal).Take(12)));
        T.True(otherwise <= mostOtherwise, $"{otherwise} answers that are not for use are not Excel's either, where there were {mostOtherwise}");
        if (file == "excel-whole-steps.txt") T.True(residueChecks == 3, "check all three decisions on a rounding residue");
        T.True(usable >= fewestForUse - residueChecks, $"{usable} answers are for use, expected at least {fewestForUse - residueChecks}");
    }

    /// <summary>What =SUM(IFERROR(formula,1)) was asked about.</summary>
    internal static string Inside(string formula) =>
        formula.StartsWith("SUM(IFERROR(", StringComparison.Ordinal) && formula.EndsWith(",1))", StringComparison.Ordinal) ? formula["SUM(IFERROR(".Length..^",1))".Length] : formula;

    static void TwoAnswers()
    {
        int differ = 0;
        foreach (var section in HandedOnTests.Read(Path.Combine(AppContext.BaseDirectory, "excel-two-answers.txt")))
        {
            var (book, sheet) = HandedOnTests.Fresh(section);
            foreach (string[] parts in section.Cases)
            {
                if (parts[2] != parts[3]) differ++;
                HandedOnTests.Enter(book, sheet, parts[1], parts[0] == "ordinary" ? FormulaKind.Ordinary : FormulaKind.Dynamic);
                T.True(!HandedOnTests.Usable(sheet) || HandedOnTests.Same(sheet, parts[2], 0) && HandedOnTests.Same(sheet, parts[3], 0),
                    $"={parts[1]}: {HandedOnTests.Shown(sheet)} for use; Excel for Windows {parts[2]}, Excel for Mac {parts[3]}");
                HandedOnTests.TakeOut(book, sheet);
            }
        }
        T.True(differ >= 392, $"{differ} formulas with two answers were read");
    }

    static void MacDiffers()
    {
        int read = 0;
        foreach (var section in HandedOnTests.Read(Path.Combine(AppContext.BaseDirectory, "excel-mac-differs.txt")))
        {
            var (book, sheet) = HandedOnTests.Fresh(section);
            foreach (string[] parts in section.Cases)
            {
                read++;
                HandedOnTests.Enter(book, sheet, parts[1], parts[0] == "ordinary" ? FormulaKind.Ordinary : FormulaKind.Dynamic);
                var (rows, cols) = sheet.GetSpillSize(HandedOnTests.Row, HandedOnTests.Col) ?? (1, 1);
                bool usable = false;
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < cols; c++)
                        usable |= sheet.GetState(HandedOnTests.Row + r, HandedOnTests.Col + c).Usable;
                T.True(!usable, $"={parts[1]}: {HandedOnTests.Shown(sheet)} for use; Excel for Windows {parts[2]}, Excel for Mac {parts[3]}");
                HandedOnTests.TakeOut(book, sheet);
            }
        }
        T.True(read == 735, $"{read} formulas were read");
    }

    /// <summary>
    /// The same formulas read from a file: without a result, with that of either Excel and with another one; before the check, after it, and when
    /// the user has taken the results worked out here for those that differ. Neither they nor what reads their cells is ever for use.
    /// </summary>
    static void MacDiffersInFiles()
    {
        foreach (var section in HandedOnTests.Read(Path.Combine(AppContext.BaseDirectory, "excel-mac-differs.txt")))
            foreach (string[] parts in section.Cases)
                foreach (string saved in new[] { "", parts[2], parts[3], "-4711" })
                {
                    if (saved == "...") continue;
                    var (book, sheet) = HandedOnTests.Fresh(section);
                    var readers = book.AddSheet("Readers");
                    var cells = saved.Length == 0 ? [[default]] : HandedOnTests.Table(saved);
                    book.BeginLoad();
                    for (int r = 0; r < cells.Count; r++)
                        for (int c = 0; c < cells[r].Count; c++)
                            if (r + c > 0) sheet.SetValue(HandedOnTests.Row + r, HandedOnTests.Col + c, cells[r][c]);
                    sheet.LoadFormula(HandedOnTests.Row, HandedOnTests.Col, "=" + parts[1], cells[0][0], saved.Length > 0, false,
                        parts[0] == "ordinary" ? FormulaKind.Ordinary : FormulaKind.Dynamic, cells.Count, cells[0].Count);
                    string at = $"'{sheet.Name}'!AH2";
                    string[] reading = [$"=IFERROR({at},0)", $"=SUM({at},1)", $"=IFERROR(N({at}),0)", $"=COUNT({at}:AS13)"];
                    for (int c = 0; c < reading.Length; c++) readers.SetFormula(0, c, reading[c]);
                    book.EndLoad();
                    Check("read");
                    book.VerifySaved();
                    Check("checked");
                    book.ReleaseHolds();
                    Check("taken");

                    void Check(string when)
                    {
                        bool usable = sheet.IsUsable(HandedOnTests.Row, HandedOnTests.Col);
                        for (int c = 0; c < reading.Length; c++) usable |= readers.IsUsable(0, c);
                        T.True(!usable, $"={parts[1]} with {(saved.Length == 0 ? "no result" : saved)} in the file, {when}: for use");
                    }
                }
    }
}
