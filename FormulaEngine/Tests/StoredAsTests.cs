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
        T.RunLong("each typed formula in the form in which Excel stores it, and the ordinary ones as array formulas too", () => Asked("excel-stored-as.txt", fewestForUse: 33659, mostOtherwise: 13131));
        T.RunLong("names that hand on cells, and names whose formulas use such names", () => Asked("excel-names.txt", fewestForUse: 5596, mostOtherwise: 3744));
        T.RunLong("the names that people give: a range, a range that grows, a rate, a total, a LAMBDA", () => Asked("excel-names-everyday.txt", fewestForUse: 1996, mostOtherwise: 94));
        T.RunLong("names that hand on cells, with other contents of the cells", () => Asked("excel-names-contents.txt", fewestForUse: 4556, mostOtherwise: 3359));
        T.RunLong("LET that ends in IF or CHOOSE with a list of tests", () => Asked("excel-let-lists.txt", fewestForUse: 10494, mostOtherwise: 5514));
        T.Run("names spelt the same that a worksheet and the workbook have, inside other names", () => Asked("excel-names-scopes.txt", fewestForUse: 1097, mostOtherwise: 11));
        T.RunLong("INDEX of cells, single values and lists, with the subscripts 0, 1 and none", () => Asked("excel-index.txt", fewestForUse: 4019, mostOtherwise: 432));
        T.RunLong("COUNTIF and others that need cells, given a list", () => Asked("excel-cells-of-lists.txt", fewestForUse: 797, mostOtherwise: 912));
        T.Run("nothing for use where Excel for Windows and Excel for Mac have two answers", TwoAnswers);
    }

    /// <summary>Answers for use that are not Excel's, by their reason.</summary>
    static readonly Dictionary<string, string> Differ = new()
    {
        ["FV(0.0000000001,@AY1:AY9,-100,-500,1)"] = "Excel loses figures to a rate close to nothing",
        ["FV(0.0000000001,10,@AY1:AY9,-500,1)"] = "Excel loses figures to a rate close to nothing",
        ["RATE(@AY1:AY9,-100,500,300,1,0.5)"] = "a rate of nothing: Excel shows how far off its search ended",
        ["YIELD(DATE(2011,1,25),DATE(2011,11,15),0.0575,95.04287,@AY1:AY9,2,0)"] = "a yield that loses more than all of the price: Excel shows no answer",
        ["LINEST(A1:A5,L1:L5,@AY1:AY9,FALSE)"] = "a slope of nothing: Excel shows what the rounding leaves",
        ["LINEST(A1:A5,L1:L5,@AY1:AY9,TRUE)"] = "a slope of nothing: Excel shows what the rounding leaves",
        // Where the formula stood.
        ["COLUMN()"] = "the column of another cell",
    };

    /// <summary>
    /// The formulas of one file. The counts are as they are now: the fewest answers for use, and the most answers for viewing only, or
    /// not calculated, where Excel has another.
    /// </summary>
    static void Asked(string file, int fewestForUse, int mostOtherwise)
    {
        int formulas = 0, usable = 0, viewed = 0, otherwise = 0;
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
                    bool ordinary = parts[0] == "ordinary";
                    One(parts[1], ordinary ? FormulaKind.Ordinary : FormulaKind.Dynamic, parts[2], "");
                    if (ordinary && parts[^1] != "-") One(parts[1], FormulaKind.Dynamic, parts[^1], " (as an array formula)");
                }

                void One(string formula, FormulaKind kind, string there, string called)
                {
                    HandedOnTests.Enter(book, sheet, formula, kind);
                    bool forUse = HandedOnTests.Usable(sheet), same = HandedOnTests.Same(sheet, there, EdgeTests.Allowed(formula));
                    if (forUse) Interlocked.Increment(ref usable); else Interlocked.Increment(ref same ? ref viewed : ref otherwise);
                    if (!same)
                    {
                        string what = $"={formula}{called}: Excel {there}, here {HandedOnTests.Shown(sheet)}";
                        lines.Add((forUse ? "use\t" : "view\t") + what);
                        if (forUse && !Differ.ContainsKey(formula)) wrong.Add(what);
                    }
                    HandedOnTests.TakeOut(book, sheet);
                }
            });
        }
        if (Environment.GetEnvironmentVariable("LIST_DIFFERENCES") is { Length: > 0 } wanted) File.WriteAllLines(wanted + "." + Path.GetFileName(file), lines.Order(StringComparer.Ordinal));
        T.Note($"{file}: {formulas} formulas; {usable} answers for use; for viewing only {viewed} as Excel has them and {otherwise} that are not, or are not calculated.");
        T.True(wrong.IsEmpty, $"{wrong.Count} answers for use are not Excel's: " + string.Join("; ", wrong.Order(StringComparer.Ordinal).Take(12)));
        T.True(otherwise <= mostOtherwise, $"{otherwise} answers that are not for use are not Excel's either, where there were {mostOtherwise}");
        T.True(usable >= fewestForUse, $"{usable} answers are for use, where there were {fewestForUse}");
    }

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
}
