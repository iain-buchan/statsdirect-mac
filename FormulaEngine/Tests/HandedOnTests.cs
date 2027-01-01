using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// What IF, CHOOSE, IFS, SWITCH, IFERROR, IFNA, LET, LAMBDA and their kin hand on to what stands round them: an argument left
/// empty, an empty cell, one cell, a range; and what each function makes of them in every place where one may stand. Excel for
/// Windows answered each formula in the three ways of entering it (excel-handed-on.txt): as an ordinary formula, as an old array
/// formula, and typed, which is one of the two forms that StoredAsTests looks at. What is given for use must be its answer, in
/// every cell that is filled. Of the others those that are not its answer are counted, and the count may not grow.
/// </summary>
static class HandedOnTests
{
    /// <summary>The most answers for viewing only, or not calculated, where Excel has another: as many as there are now.</summary>
    const int MostOtherwise = 5006;
    /// <summary>The fewest answers for use: as many as there are now.</summary>
    const int FewestForUse = 37272;

    /// <summary>Where each formula stood in Excel, right of every cell that the formulas read: AH2.</summary>
    internal const int Row = 1, Col = 33;

    static readonly (FormulaKind Kind, string Called)[] Ways = [(FormulaKind.Ordinary, ""), (FormulaKind.Fixed, " (array)")];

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
        // A5 is empty, B1:B3 are 10, 20, 30. Excel's answers to each as an ordinary formula and as an array formula.
        (string Formula, string Ordinary, string Array)[] asked =
        [
            ("Cells", "0", "0"), ("COUNTA(Cells)", "0", "1"), ("COUNTA(HSTACK(1,Cells))", "2", "1"), ("LEN(Cells)", "0", "0"), ("ISREF(Cells)", "TRUE", "FALSE"),
            ("COUNTA(1,Call)", "2", "2"), ("COUNTA(Call,1)", "2", "2"), ("ISREF(Call)", "FALSE", "FALSE"), ("SUM(List)", "60", "60"), ("COUNT(List,1)", "4", "4"),
        ];
        (string Formula, FormulaKind Kind, string There)[] cases = [.. asked.SelectMany(one => new[] { ("=" + one.Formula, FormulaKind.Ordinary, one.Ordinary), ("=" + one.Formula, FormulaKind.Dynamic, one.Array) })];
        for (int turn = 0; turn < cases.Length; turn++)
        {
            var (book, sheet) = Fresh([("B1", "10"), ("B2", "20"), ("B3", "30")], [("Cells", "IFERROR(1/0,Sheet1!$A$5)"), ("Call", "LAMBDA(x,IFERROR(1/0,x))(Sheet1!$A$5)"), ("List", "LAMBDA(x,IF(TRUE,x))(Sheet1!$B$1:$B$3)")]);
            for (int i = 0; i < cases.Length; i++) sheet.SetFormula(10 + (i + turn) % cases.Length * 2, 6, cases[(i + turn) % cases.Length].Formula, cases[(i + turn) % cases.Length].Kind, 1, 1);
            book.Recalculate();
            for (int i = 0; i < cases.Length; i++)
            {
                var here = sheet.GetValue(10 + i * 2, 6);
                T.True(!sheet.GetState(10 + i * 2, 6).Usable || EdgeTests.Judge(here, cases[i].There, 0) == EdgeTests.Judged.Same, $"{cases[i].Formula} ({cases[i].Kind}) beside the others, turn {turn}: {Book.Show(here)}, in Excel {cases[i].There}");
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
        var section = Read(Path.Combine(AppContext.BaseDirectory, "excel-handed-on.txt"))[^1];
        var (names, cases) = (section.Names, section.Cases);
        var typed = cases.Select(parts => Regex.Replace(parts[0], @"(?<![\w.])QE(?![\w.])", "@AY1:AY9")).Where(text => text.Contains('@')).Distinct().ToList();
        var entry = new FormulaEntry(["Sheet1"], [.. names.Select(name => (name.Name, name.Formula, (string?)null))]);
        var wrong = new ConcurrentBag<string>();
        int compared = 0;
        foreach (bool dynamic in new[] { false, true })
            Parallel.ForEach(Partitioner.Create(0, typed.Count, 250), range =>
            {
                (Workbook Book, Sheet Sheet)[] both = [Fresh(section), Fresh(section)];
                for (int i = range.Item1; i < range.Item2; i++)
                {
                    string? file;
                    lock (entry) file = entry.ToFile(typed[i], "Sheet1", dynamic);
                    if (file == null) continue;
                    var shown = new string[2];
                    for (int k = 0; k < 2; k++)
                    {
                        var (book, sheet) = both[k];
                        Enter(book, sheet, k == 0 ? typed[i] : file, dynamic ? FormulaKind.Dynamic : FormulaKind.Ordinary);
                        shown[k] = Shown(sheet) + (Usable(sheet) ? "" : " (viewing only)");
                        TakeOut(book, sheet);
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
        foreach (var section in sections)
        {
            var cases = section.Cases;
            formulas += cases.Count;
            Parallel.ForEach(Partitioner.Create(0, cases.Count, 250), range =>
            {
                var (book, sheet) = Fresh(section);
                for (int i = range.Item1; i < range.Item2; i++)
                    for (int k = 0; k < Ways.Length; k++)
                    {
                        string there = cases[i][cases[i].Length == 2 ? 1 : k + 1];
                        if (there == "-") continue;
                        Enter(book, sheet, cases[i][0], Ways[k].Kind);
                        bool forUse = Usable(sheet), same = Same(sheet, there, 1e-14);
                        if (forUse) Interlocked.Increment(ref usable); else Interlocked.Increment(ref same ? ref viewed : ref otherwise);
                        if (!same)
                        {
                            string what = $"={cases[i][0]}{Ways[k].Called}: Excel {there}, here {Shown(sheet)}";
                            lines.Add((forUse ? "use\t" : "view\t") + what);
                            if (forUse) wrong.Add(what);
                        }
                        TakeOut(book, sheet);
                    }
            });
        }
        if (Environment.GetEnvironmentVariable("LIST_DIFFERENCES") is { Length: > 0 } wanted) File.WriteAllLines(wanted + ".handed-on.txt", lines.Order(StringComparer.Ordinal));
        T.Note($"{formulas} formulas in two ways: {usable} answers for use; for viewing only {viewed} as Excel has them and {otherwise} that are not, or are not calculated.");
        T.True(wrong.IsEmpty, $"{wrong.Count} answers for use are not Excel's: " + string.Join("; ", wrong.Order(StringComparer.Ordinal).Take(12)));
        T.True(otherwise <= MostOtherwise, $"{otherwise} answers that are not for use are not Excel's either, where there were {MostOtherwise}");
        T.True(usable >= FewestForUse, $"{usable} answers are for use, where there were {FewestForUse}");
    }

    /// <summary>
    /// A workbook of the file: what stands in the cells, the rows that are hidden, the names, and the parts of each line with a formula.
    /// An address and a name may have a worksheet before them, Data!B2; a name without one belongs to the workbook.
    /// </summary>
    internal sealed class Section
    {
        public readonly List<(string At, string Content)> Cells = [];
        public readonly List<string> Hidden = [];
        public readonly List<(string Name, string Formula)> Names = [];
        public readonly List<string[]> Cases = [];
    }

    internal static List<Section> Read(string file)
    {
        var sections = new List<Section>();
        foreach (string line in File.ReadLines(file))
        {
            if (line[0] == '#') continue;
            string[] parts = line.Split('\t');
            if (parts[0].StartsWith("name ", StringComparison.Ordinal)) sections[^1].Names.Add((parts[0][5..], parts[1]));
            else if (parts[0].StartsWith("hidden ", StringComparison.Ordinal)) sections[^1].Hidden.Add(parts[0][7..]);
            else if (!parts[0].StartsWith("cell ", StringComparison.Ordinal)) sections[^1].Cases.Add(parts);
            else
            {
                if (sections.Count == 0 || sections[^1].Cases.Count > 0) sections.Add(new Section());
                sections[^1].Cells.Add((parts[0][5..], parts[1]));
            }
        }
        return sections;
    }

    static (Workbook, Sheet) Fresh(List<(string At, string Content)> cells, List<(string Name, string Formula)> names)
    {
        var section = new Section();
        section.Cells.AddRange(cells);
        section.Names.AddRange(names);
        return Fresh(section);
    }

    /// <summary>The workbook, and the worksheet of the formulas: the one that is named last.</summary>
    internal static (Workbook, Sheet) Fresh(Section section)
    {
        // The day on which Excel was asked: TODAY() is among the names (M_19).
        var book = new Workbook { Region = Kingdom, Today = new DateTime(2026, 12, 30, 12, 0, 0) };
        // The worksheet that the names of the file mean.
        string home = section.Names.Any(name => name.Formula.Contains("S1!", StringComparison.Ordinal)) ? "S1" : "Sheet1";
        (Sheet Sheet, string Own) On(string at)
        {
            int mark = at.IndexOf('!');
            string name = mark < 0 ? home : at[..mark];
            var sheet = book.FindSheet(name);
            if (sheet == null)
            {
                sheet = book.AddSheet(name);
                sheet.SetHiddenRows([], false);
            }
            return (sheet, at[(mark + 1)..]);
        }
        Sheet last = On(section.Cells[^1].At).Sheet;
        foreach (var (at, content) in section.Cells)
        {
            var (sheet, a1) = On(at);
            var (row, col) = Book.At(a1);
            if (content[0] is '=' or '#') sheet.SetFormula(row, col, content[0] == '#' ? "=" + content : content);
            else sheet.SetValue(row, col, EdgeTests.Read(content));
        }
        foreach (var rows in section.Hidden.Select(On).GroupBy(row => row.Sheet, row => int.Parse(row.Own) - 1))
            rows.Key.SetHiddenRows([.. rows.Order().Select(row => (row, row))], false);
        foreach (var (name, formula) in section.Names)
            if (name.Contains('!')) book.DefineName(On(name).Own, formula, On(name).Sheet);
            else book.DefineName(name, formula);
        book.Recalculate();
        return (book, last);
    }

    /// <summary>The formula alone in its place.</summary>
    internal static void Enter(Workbook book, Sheet sheet, string formula, FormulaKind kind)
    {
        sheet.SetFormula(Row, Col, "=" + formula, kind, 1, 1);
        book.Recalculate();
    }

    internal static void TakeOut(Workbook book, Sheet sheet)
    {
        sheet.Clear(Row, Col);
        book.Recalculate();
    }

    internal static bool Usable(Sheet sheet) => sheet.GetState(Row, Col).Usable;

    /// <summary>Whether the formula fills the cells that it filled in Excel, with the same in each: numbers to fifteen figures, or to the share that is allowed.</summary>
    internal static bool Same(Sheet sheet, string there, double allowed)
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

        bool One(Value here, string there) => EdgeTests.Judge(here, there, allowed) is EdgeTests.Judged.Same or EdgeTests.Judged.Close;
    }

    /// <summary>The values of an answer, row by row: {1,"a";2,TRUE}, or one value alone.</summary>
    internal static List<List<Value>> Table(string answer)
    {
        if (answer[0] != '{') return [[EdgeTests.Read(answer)]];
        var rows = new List<List<Value>> { new() };
        bool quoted = false;
        for (int i = 1, start = 1; i < answer.Length; i++)
        {
            char at = answer[i];
            if (quoted && at == '\\') { i++; continue; }
            if (at == '"') quoted = !quoted;
            if (quoted || at is not (',' or ';' or '}')) continue;
            rows[^1].Add(EdgeTests.Read(answer[start..i]));
            if (at == ';') rows.Add([]);
            start = i + 1;
        }
        return rows;
    }

    /// <summary>What the formula shows, with every cell that it fills, as the file writes it.</summary>
    internal static string Shown(Sheet sheet)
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
