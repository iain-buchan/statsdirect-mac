using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// What IF, CHOOSE, IFS, SWITCH, IFERROR, IFNA, LET, LAMBDA and their kin hand on to what stands round them: an argument left
/// empty, an empty cell, one cell, a range; and what each function makes of them in every place where one may stand. Excel for
/// Windows answered each formula in the three ways of entering it (excel-handed-on.txt). What is given for use must be its
/// answer, in every cell that is filled. Of the others those that are not its answer are counted, and the count may not grow.
/// </summary>
static class HandedOnTests
{
    /// <summary>The most answers for viewing only, or not calculated, where Excel has another: as many as there are now.</summary>
    const int MostOtherwise = 6488;
    /// <summary>The fewest answers for use: as many as there are now.</summary>
    const int FewestForUse = 60734;

    /// <summary>Where each formula stood in Excel, right of every cell that the formulas read: AH2.</summary>
    const int Row = 1, Col = 33;

    static readonly (FormulaKind Kind, string Called)[] Ways = [(FormulaKind.Ordinary, ""), (FormulaKind.Fixed, " (array)"), (FormulaKind.Dynamic, " (dynamic)")];

    /// <summary>The computer that Excel answered on was set to the United Kingdom: DOLLAR writes pounds there.</summary>
    static readonly Region Kingdom = new("dmy", false, "/", ".", ",", "\u00a3", false,
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"]);

    public static void All()
    {
        T.RunLong("Excel's answers for what IF, IFERROR and their kin hand on", Asked);
        T.Run("one use of a name leaves its other uses as they are", OneNameTwice);
        T.RunLong("@ before a range gives from the file what it gave where it was typed, in every place of every function", AtSigns);
    }

    /// <summary>The tree of a name's formula serves every formula that uses the name: what one place makes of it is not told to the others.</summary>
    static void OneNameTwice()
    {
        // A5 is empty, B1:B3 are 10, 20, 30. Excel's answers, each in a workbook where the other formulas stand before it and after it.
        (string Formula, string There)[] cases =
        [
            ("=Cells", "0"), ("=COUNTA(Cells)", "0"), ("=COUNTA(HSTACK(1,Cells))", "2"), ("=LEN(Cells)", "0"), ("=ISREF(Cells)", "TRUE"),
            ("=COUNTA(1,Call)", "2"), ("=COUNTA(Call,1)", "2"), ("=ISREF(Call)", "FALSE"), ("=SUM(List)", "60"), ("=COUNT(List,1)", "4"),
        ];
        for (int turn = 0; turn < cases.Length; turn++)
        {
            var (book, sheet) = Fresh([("B1", "10"), ("B2", "20"), ("B3", "30")], [("Cells", "IFERROR(1/0,Sheet1!$A$5)"), ("Call", "LAMBDA(x,IFERROR(1/0,x))(Sheet1!$A$5)"), ("List", "LAMBDA(x,IF(TRUE,x))(Sheet1!$B$1:$B$3)")]);
            for (int i = 0; i < cases.Length; i++) sheet.SetFormula(10 + (i + turn) % cases.Length * 2, 6, cases[(i + turn) % cases.Length].Formula, FormulaKind.Dynamic, 1, 1);
            book.Recalculate();
            for (int i = 0; i < cases.Length; i++)
            {
                var here = sheet.GetValue(10 + i * 2, 6);
                T.True(!sheet.GetState(10 + i * 2, 6).Usable || EdgeTests.Judge(here, cases[i].There, 0) == EdgeTests.Judged.Same, $"{cases[i].Formula} beside the others, turn {turn}: {Book.Show(here)}, in Excel {cases[i].There}");
            }
        }
    }

    /// <summary>
    /// @ before a range, typed wherever the recorded formulas have the name QE: in every place of every function. An ordinary formula
    /// reads one cell of a range for many of them by itself, and the file then holds no @; but a function of the former Analysis
    /// ToolPak refuses the range, and TEXTJOIN takes its delimiters in turn. (Excel for Windows showed the first: =ERFC(@C1:C9) was
    /// saved as =ERFC(C1:C9), which is #VALUE!.)
    /// </summary>
    static void AtSigns()
    {
        var (cells, names, cases) = Read(Path.Combine(AppContext.BaseDirectory, "excel-handed-on.txt"))[^1];
        var typed = cases.Select(parts => Regex.Replace(parts[0], @"(?<![\w.])QE(?![\w.])", "@AY1:AY9")).Where(text => text.Contains('@')).Distinct().ToList();
        var entry = new FormulaEntry(["Sheet1"], [.. names.Select(name => (name.Name, name.Formula, (string?)null))]);
        var wrong = new ConcurrentBag<string>();
        int compared = 0;
        foreach (bool dynamic in new[] { false, true })
            Parallel.ForEach(Partitioner.Create(0, typed.Count, 250), range =>
            {
                (Workbook Book, Sheet Sheet)[] both = [Fresh(cells, names), Fresh(cells, names)];
                for (int i = range.Item1; i < range.Item2; i++)
                {
                    string? file;
                    lock (entry) file = entry.ToFile(typed[i], "Sheet1", dynamic);
                    if (file == null) continue;
                    var shown = new string[2];
                    for (int k = 0; k < 2; k++)
                    {
                        var (book, sheet) = both[k];
                        sheet.SetFormula(Row, Col, "=" + (k == 0 ? typed[i] : file), dynamic ? FormulaKind.Dynamic : FormulaKind.Ordinary, 1, 1);
                        book.Recalculate();
                        shown[k] = Shown(sheet) + (sheet.GetState(Row, Col).Usable ? "" : " (viewing only)");
                        sheet.Clear(Row, Col);
                        book.Recalculate();
                    }
                    Interlocked.Increment(ref compared);
                    if (shown[0] != shown[1]) wrong.Add($"={typed[i]}{(dynamic ? " (dynamic)" : "")}: {shown[0]}, and from the file ={file}: {shown[1]}");
                }
            });
        T.Note($"{typed.Count} formulas with @ before a range, {compared} compared with what the file holds");
        T.True(compared > 4000, $"only {compared} formulas were compared");
        T.True(wrong.IsEmpty, $"{wrong.Count} formulas mean something else in the file: " + string.Join("; ", wrong.Order(StringComparer.Ordinal).Take(8)));
    }

    static void Asked()
    {
        var sections = Read(Path.Combine(AppContext.BaseDirectory, "excel-handed-on.txt"));
        int formulas = 0, usable = 0, viewed = 0, otherwise = 0;
        var wrong = new ConcurrentBag<string>();
        var lines = new ConcurrentBag<string>();
        foreach (var (cells, names, cases) in sections)
        {
            formulas += cases.Count;
            Parallel.ForEach(Partitioner.Create(0, cases.Count, 250), range =>
            {
                var (book, sheet) = Fresh(cells, names);
                for (int i = range.Item1; i < range.Item2; i++)
                    for (int k = 0; k < 3; k++)
                    {
                        string there = cases[i][cases[i].Length == 2 ? 1 : k + 1];
                        if (there == "-") continue;
                        sheet.SetFormula(Row, Col, "=" + cases[i][0], Ways[k].Kind, 1, 1);
                        book.Recalculate();
                        bool forUse = sheet.GetState(Row, Col).Usable, same = Same(sheet, there);
                        if (forUse) Interlocked.Increment(ref usable); else Interlocked.Increment(ref same ? ref viewed : ref otherwise);
                        if (!same)
                        {
                            string what = $"={cases[i][0]}{Ways[k].Called}: Excel {there}, here {Shown(sheet)}";
                            lines.Add((forUse ? "use\t" : "view\t") + what);
                            if (forUse) wrong.Add(what);
                        }
                        sheet.Clear(Row, Col);
                        book.Recalculate();
                    }
            });
        }
        if (Environment.GetEnvironmentVariable("LIST_DIFFERENCES") is { Length: > 0 } wanted) File.WriteAllLines(wanted + ".handed-on.txt", lines.Order(StringComparer.Ordinal));
        T.Note($"{formulas} formulas in three ways: {usable} answers for use; for viewing only {viewed} as Excel has them and {otherwise} that are not, or are not calculated.");
        T.True(wrong.IsEmpty, $"{wrong.Count} answers for use are not Excel's: " + string.Join("; ", wrong.Order(StringComparer.Ordinal).Take(12)));
        T.True(otherwise <= MostOtherwise, $"{otherwise} answers that are not for use are not Excel's either, where there were {MostOtherwise}");
        T.True(usable >= FewestForUse, $"{usable} answers are for use, where there were {FewestForUse}");
    }

    /// <summary>The workbooks of the file: what stands in the cells, the names, and each formula with Excel's one answer or its three.</summary>
    static List<(List<(string At, string Content)> Cells, List<(string Name, string Formula)> Names, List<string[]> Cases)> Read(string file)
    {
        var sections = new List<(List<(string, string)> Cells, List<(string, string)> Names, List<string[]> Cases)>();
        foreach (string line in File.ReadLines(file))
        {
            if (line[0] == '#') continue;
            string[] parts = line.Split('\t');
            if (parts[0].StartsWith("name ", StringComparison.Ordinal)) { sections[^1].Names.Add((parts[0][5..], parts[1])); continue; }
            if (!parts[0].StartsWith("cell ", StringComparison.Ordinal)) { sections[^1].Cases.Add(parts); continue; }
            if (sections.Count == 0 || sections[^1].Cases.Count > 0) sections.Add(([], [], []));
            sections[^1].Cells.Add((parts[0][5..], parts[1]));
        }
        return sections;
    }

    static (Workbook, Sheet) Fresh(List<(string At, string Content)> cells, List<(string Name, string Formula)> names)
    {
        var book = new Workbook { Region = Kingdom };
        var sheet = book.AddSheet("Sheet1");
        sheet.SetHiddenRows([], false);
        foreach (var (at, content) in cells)
        {
            var (row, col) = Book.At(at);
            if (content[0] is '=' or '#') sheet.SetFormula(row, col, content[0] == '#' ? "=" + content : content);
            else sheet.SetValue(row, col, EdgeTests.Read(content));
        }
        foreach (var (name, formula) in names) book.DefineName(name, formula);
        book.Recalculate();
        return (book, sheet);
    }

    /// <summary>Whether the formula fills the cells that it filled in Excel, with the same in each: numbers to fifteen figures.</summary>
    static bool Same(Sheet sheet, string there)
    {
        var (rows, cols) = sheet.GetSpillSize(Row, Col) ?? (1, 1);
        if (there[0] != '{') return rows == 1 && cols == 1 && One(sheet.GetValue(Row, Col), there);
        int r = 0, c = 0, start = 1;
        bool quoted = false;
        for (int i = 1; i < there.Length; i++)
        {
            char at = there[i];
            if (quoted && at == '\\') { i++; continue; }
            if (at == '"') quoted = !quoted;
            if (quoted || at is not (',' or ';' or '}')) continue;
            if (r >= rows || c >= cols || !One(sheet.GetValue(Row + r, Col + c), there[start..i])) return false;
            start = i + 1;
            if (at == ',') { c++; continue; }
            if (c != cols - 1) return false;
            r++; c = 0;
        }
        return r == rows;

        static bool One(Value here, string there) => EdgeTests.Judge(here, there, 1e-14) is EdgeTests.Judged.Same or EdgeTests.Judged.Close;
    }

    /// <summary>What the formula shows, with every cell that it fills, as the file writes it.</summary>
    static string Shown(Sheet sheet)
    {
        var (rows, cols) = sheet.GetSpillSize(Row, Col) ?? (1, 1);
        if (rows == 1 && cols == 1) return Book.Show(sheet.GetValue(Row, Col));
        var text = new StringBuilder("{");
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                text.Append(r > 0 && c == 0 ? ";" : c > 0 ? "," : "").Append(Book.Show(sheet.GetValue(Row + r, Col + c)));
        return text.Append('}').ToString();
    }
}
