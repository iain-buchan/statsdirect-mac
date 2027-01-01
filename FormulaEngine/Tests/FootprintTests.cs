using System.Text.RegularExpressions;
using System.Collections.Concurrent;
using System.Globalization;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// The cells that Excel fills and this engine does not. Where a formula is not calculated here, or is for viewing only, Excel may fill
/// more cells than are filled here, and each of them is empty to whoever reads it. So none may count as a missing value: the readers
/// of a cell that Excel's array fills, and that stays empty here, are for viewing only, and the page refuses the cell by name.
/// (=IFERROR(COUNTIF(INDEX(SEQUENCE(8),0),20),-1) fills eight cells: COUNTIF answers with an error for each value of a list. Found by
/// Codex on 30 December 2026.)
/// </summary>
static class FootprintTests
{
    /// <summary>Cells below, right of and beside the formula, by their distance from it.</summary>
    static readonly (int Down, int Across)[] Looked = [(1, 0), (0, 1), (1, 1), (2, 0), (0, 2), (5, 0)];

    public static void All()
    {
        T.RunLong("a cell that Excel's array fills and ours does not is no missing value", Recorded);
        T.RunLong("the same for the arrays that Excel wrote as text", Written);
        T.RunLong("a recorded formula inside another holds as many errors as in Excel", Counted);
    }

    /// <summary>The lists in which Excel was not asked what an ordinary formula gives as an array formula.</summary>
    static readonly string[] OnlyAsTyped = ["excel-list-of-one.txt", "excel-inside-others.txt"];

    /// <summary>The lists that hold every value of an array.</summary>
    static readonly string[] Lists = ["excel-handed-on.txt", "excel-stored-as.txt", "excel-names.txt", "excel-names-contents.txt", "excel-names-everyday.txt", "excel-names-scopes.txt", "excel-index.txt", "excel-cells-of-lists.txt", "excel-two-answers.txt", "excel-damaged.txt", "excel-errors-and-lists.txt", "excel-lambda-forms.txt", "excel-blank-cells.txt", "excel-named-lookups.txt", "excel-row-in-arrays.txt", .. OnlyAsTyped];

    static void Recorded()
    {
        var found = new Found();
        // (The last one has the answers of both Excels: the cells of either.)
        foreach (string file in Lists.Append("excel-mac-differs.txt"))
            foreach (var section in HandedOnTests.Read(Path.Combine(AppContext.BaseDirectory, file)))
            {
                // The formula, and the array that Excel fills with it. (In the first file the answer to the typed formula comes last.)
                bool first = file == "excel-handed-on.txt";
                var arrays = section.Cases.Where(parts => parts[0] != "-").SelectMany(parts => (first ? parts[^1..] : parts[2..]).Where(there => there[0] == '{')
                    .Select(there => (parts[first ? 0 : 1], SizeOf(there)))).Distinct().ToList();
                found.Look(arrays, 1, 33, () => HandedOnTests.Fresh(section));
            }
        found.Told("footprints");
        T.True(found.Arrays > 28000 && found.CertainInDoubt > 10, $"only {found.Arrays} arrays were looked at, {found.CertainInDoubt} of a certain size and for viewing only");
    }

    /// <summary>
    /// Each recorded formula inside =SUM(IFERROR(formula,1)): the sum of the numbers that Excel gave, and one for each error. What is for use here has
    /// to be that, so that one error in the place of several shows where they are never seen themselves. Left out: what a call of a LAMBDA hands on
    /// where Excel shows one value of it alone (inside another function it gives them all: SUM(DDB(2400,300,10,1,LAMBDA(x,IF(TRUE,x))(AX1:AX6))) is
    /// 12600 in excel-stored-as.txt); the formulas that Excel was asked inside another themselves (excel-inside-others.txt); an array that did not
    /// fit under its cell; one of twenty columns, for no more were written down; and the known differences.
    /// </summary>
    static void Counted()
    {
        var wrong = new ConcurrentBag<string>();
        int used = 0, asked = 0;
        var askedThemselves = HandedOnTests.Read(Path.Combine(AppContext.BaseDirectory, "excel-inside-others.txt")).SelectMany(section => section.Cases)
            .Where(parts => parts[0] != "-" && StoredAsTests.Inside(parts[1]) != parts[1]).Select(parts => StoredAsTests.Inside(parts[1])).ToHashSet();
        foreach (string file in Lists)
            foreach (var section in HandedOnTests.Read(Path.Combine(AppContext.BaseDirectory, file)))
            {
                // The answer of the array formula comes last. (SUM counts a single logical value or text otherwise than it does in an array.)
                bool first = file == "excel-handed-on.txt", onlyAsTyped = OnlyAsTyped.Contains(file);
                var ofLambda = LeadToALambda(section.Names);
                var cases = section.Cases.Where(parts => (onlyAsTyped ? parts[0] == "array" : parts[0] is not ("-" or "old")) && parts[^1] is not ("-" or "TRUE" or "FALSE" or "#SPILL!") && parts[^1][0] != '"' &&
                        (parts[^1][0] == '{' ? SizeOf(parts[^1]).Cols < 20 : !Words(parts[first ? 0 : 1]).Any(ofLambda.Contains)))
                    .Select(parts => (Formula: parts[first ? 0 : 1], Sum: SumOf(parts[^1]))).Distinct().ToList();
                if (cases.Count == 0) continue;
                Parallel.ForEach(Partitioner.Create(0, cases.Count, 200), range =>
                {
                    var (book, sheet) = HandedOnTests.Fresh(section);
                    for (int i = range.Item1; i < range.Item2; i++)
                    {
                        var (formula, sum) = cases[i];
                        if (StoredAsTests.Differ.ContainsKey(formula) || askedThemselves.Contains(formula)) continue;
                        HandedOnTests.Enter(book, sheet, $"SUM(IFERROR({formula},1))", FormulaKind.Dynamic);
                        Interlocked.Increment(ref asked);
                        if (HandedOnTests.Usable(sheet))
                        {
                            Interlocked.Increment(ref used);
                            Value here = sheet.GetValue(1, 33);
                            if (!here.IsNumber || Math.Abs(here.Number - sum) > Math.Max(1e-9, EdgeTests.Allowed(formula)) * Math.Max(1, Math.Abs(sum))) wrong.Add($"{file} ={formula}: {Book.Show(here)} here, {sum.ToString("R", CultureInfo.InvariantCulture)} in Excel");
                        }
                        HandedOnTests.TakeOut(book, sheet);
                    }
                });
            }
        if (Environment.GetEnvironmentVariable("LIST_DIFFERENCES") is { Length: > 0 } wanted) File.WriteAllLines(wanted + ".counted.txt", wrong.Order(StringComparer.Ordinal));
        T.Note($"{asked} formulas inside another, {used} for use");
        T.True(wrong.IsEmpty, $"{wrong.Count} otherwise: " + string.Join("; ", wrong.Order(StringComparer.Ordinal).Take(8)));
    }

    static string[] Words(string formula) => Regex.Split(formula, @"[^\w.\\]+");

    /// <summary>LAMBDA, and the names whose formulas lead to one.</summary>
    static HashSet<string> LeadToALambda(List<(string Name, string Formula)> names)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "LAMBDA" };
        for (int before = 0; before < found.Count;)
        {
            before = found.Count;
            foreach (var (name, formula) in names)
                if (Words(formula).Any(found.Contains)) found.Add(name[(name.LastIndexOf('!') + 1)..]);
        }
        return found;
    }

    /// <summary>The numbers of an answer as a file writes it, and one for each error.</summary>
    static double SumOf(string there)
    {
        double sum = 0;
        bool quoted = false;
        for (int i = there[0] == '{' ? 1 : 0, start = i; i <= there.Length; i++)
        {
            char at = i < there.Length ? there[i] : '}';
            if (quoted && at == '\\') { i++; continue; }
            if (at == '"') quoted = !quoted;
            if (quoted || at is not (',' or ';' or '}')) continue;
            string item = there[start..i];
            start = i + 1;
            if (item.StartsWith('#')) sum++;
            else if (item.Length > 0 && item[0] != '"' && item is not ("TRUE" or "FALSE")) sum += double.Parse(item, CultureInfo.InvariantCulture);
            if (at == '}') break;
        }
        return sum;
    }

    /// <summary>The older lists asked for =ARRAYTOTEXT(formula,1), which tells how large the array is.</summary>
    static void Written()
    {
        var found = new Found();
        foreach (string file in (string[])["excel-lists.txt", "excel-nested.txt", "excel-edges.txt"])
        {
            string[] lines = [.. File.ReadLines(Path.Combine(AppContext.BaseDirectory, file)).Where(line => line[0] != '#')];
            string of = "S1";
            var arrays = new Dictionary<string, List<(string, (int, int))>>();
            foreach (string[] parts in lines.Select(line => line.Split('\t')))
            {
                if (parts[0] == "sheet") of = parts[1];
                if (!char.IsAsciiDigit(parts[0][0])) continue;
                string formula = parts[1].StartsWith("_xlfn.", StringComparison.Ordinal) ? parts[1][6..] : parts[1], there = parts[^1];
                if (!formula.StartsWith("ARRAYTOTEXT(", StringComparison.Ordinal) || !formula.EndsWith(",1)", StringComparison.Ordinal) || !there.StartsWith("\"{", StringComparison.Ordinal)) continue;
                var size = SizeOf(there[1..^1].Replace("\\\"", "\""));
                if (size == (1, 1)) continue;
                if (!arrays.TryGetValue(of, out var list)) arrays[of] = list = [];
                list.Add((formula[12..^3], size));
            }
            foreach (var (name, list) in arrays) found.Look([.. list.Distinct()], 3, 1300, () => Workbook(lines, name));
        }
        found.Told("written");
        T.True(found.Arrays > 1000 && found.CertainInDoubt > 180, $"only {found.Arrays} arrays were looked at, {found.CertainInDoubt} of a certain size and for viewing only");
    }

    /// <summary>The cells and the names of such a list, without its formulas.</summary>
    static (Workbook, Sheet) Workbook(string[] lines, string name)
    {
        var book = new Workbook();
        Sheet? sheet = null;
        foreach (string[] parts in lines.Select(line => line.Split('\t')))
        {
            if (parts[0] == "area" || char.IsAsciiDigit(parts[0][0])) continue;
            if (parts[0] == "name") { book.DefineName(parts[1], "=" + parts[2]); continue; }
            if (parts[0] == "sheet" || sheet == null)
            {
                sheet = book.AddSheet(parts[0] == "sheet" ? parts[1] : "S1");
                sheet.SetHiddenRows([], false);
                if (parts[0] == "sheet") continue;
            }
            if (parts[0] == "run")
            {
                var (first, column) = Book.At(parts[1]);
                double start = double.Parse(parts[3], CultureInfo.InvariantCulture), step = double.Parse(parts[4], CultureInfo.InvariantCulture);
                for (int i = 0; i < int.Parse(parts[2], CultureInfo.InvariantCulture); i++) sheet.SetValue(first + i, column, Value.Num(start + step * i));
                continue;
            }
            var (row, col) = Book.At(parts[0]);
            if (parts[1][0] == '=') sheet.SetFormula(row, col, parts[1]);
            else sheet.SetValue(row, col, EdgeTests.Read(parts[1]));
        }
        book.Recalculate();
        return (book, book.FindSheet(name)!);
    }

    sealed class Found
    {
        readonly ConcurrentBag<string> wrong = [], otherSizes = [];
        int arrays, cells, certain, certainInDoubt;

        public int Arrays => arrays;
        /// <summary>How often an array for viewing only had a size that is certain.</summary>
        public int CertainInDoubt => certainInDoubt;

        /// <summary>Each formula alone in its cell of a worksheet: entered, and read from a file that names its first cell alone, with a result of any kind.</summary>
        public void Look(List<(string Formula, (int Rows, int Cols) Size)> asked, int row, int col, Func<(Workbook, Sheet)> fresh)
        {
            if (asked.Count == 0) return;
            Parallel.ForEach(Partitioner.Create(0, asked.Count, 200), range =>
            {
                var (book, sheet) = fresh();
                var readers = book.AddSheet("Readers of it");
                for (int k = 0; k < Looked.Length; k++) readers.SetFormula(k, 0, $"=ISBLANK('{sheet.Name}'!{Address(row + Looked[k].Down, col + Looked[k].Across)})");
                for (int i = range.Item1; i < range.Item2; i++)
                    foreach (bool loaded in (bool[])[false, true])
                    {
                        var (formula, (rows, cols)) = asked[i];
                        if (loaded)
                        {
                            book.BeginLoad();
                            sheet.LoadFormula(row, col, "=" + formula, Value.Num(-1), true, false, FormulaKind.Dynamic);
                            book.EndLoad();
                            book.VerifySaved();
                        }
                        else sheet.SetFormula(row, col, "=" + formula, FormulaKind.Dynamic, 1, 1);
                        book.Recalculate();
                        Interlocked.Increment(ref arrays);
                        // A size that is called certain is Excel's, also where the values are for viewing only (Shape.CertainSize).
                        if (!loaded && book.Formulas.Definition(sheet.Columns[col]!.Formulas![row] - 1).SizeIsCertain && sheet.GetValue(row, col) is not { IsError: true, Error: ErrorCode.Unsupported })
                        {
                            Interlocked.Increment(ref certain);
                            if (!sheet.IsUsable(row, col)) Interlocked.Increment(ref certainInDoubt);
                            var here = sheet.GetSpillSize(row, col) ?? (1, 1);
                            if (here != (rows, cols)) otherSizes.Add($"={formula}: {here.Item1}x{here.Item2} here, {rows}x{cols} in Excel");
                        }
                        for (int k = 0; k < Looked.Length; k++)
                        {
                            var (down, across) = Looked[k];
                            if (down >= rows || across >= cols) continue;
                            Interlocked.Increment(ref cells);
                            if (sheet.GetValue(row + down, col + across).Kind != ValueKind.Empty) continue;
                            bool read = readers.GetState(k, 0).Usable, refused = book.Calc.DoubtfulRanges().Any(room => ReferenceEquals(room.Sheet, sheet) &&
                                row + down >= room.Row && row + down <= room.RowEnd && col + across >= room.Col && col + across <= room.ColEnd);
                            if (read || !refused) wrong.Add($"={formula}{(loaded ? " (from a file)" : "")} fills {rows}x{cols} cells in Excel; {Address(row + down, col + across)} is empty here and {(read ? "may be read" : "not refused")}");
                        }
                        sheet.Clear(row, col);
                        book.Recalculate();
                    }
            });
        }

        public void Told(string called)
        {
            if (Environment.GetEnvironmentVariable("LIST_DIFFERENCES") is { Length: > 0 } wanted) File.WriteAllLines($"{wanted}.{called}.txt", wrong.Order(StringComparer.Ordinal));
            T.Note($"{arrays} times an array of Excel's, {cells} of its cells looked at; the size of {certain} is certain from their text, and {certainInDoubt} of them are for viewing only");
            T.True(otherSizes.IsEmpty, $"{otherSizes.Count} arrays called certain in size have another in Excel: " + string.Join("; ", otherSizes.Order(StringComparer.Ordinal).Take(8)));
            T.True(wrong.IsEmpty, $"{wrong.Count} cells count as empty: " + string.Join("; ", wrong.Order(StringComparer.Ordinal).Take(8)));
        }
    }

    static string Address(int row, int col)
    {
        string letters = "";
        for (int n = col + 1; n > 0; n = (n - 1) / 26) letters = (char)('A' + (n - 1) % 26) + letters;
        return letters + (row + 1);
    }

    /// <summary>The rows and the columns of an array as Excel writes it: {1,2;3,4}.</summary>
    static (int Rows, int Cols) SizeOf(string there)
    {
        int rows = 1, inAll = 1;
        bool quoted = false;
        for (int i = 1; i < there.Length; i++)
        {
            char at = there[i];
            if (quoted && at == '\\') { i++; continue; }
            if (at == '"') quoted = !quoted;
            if (quoted || at is not (',' or ';')) continue;
            inAll++;
            if (at == ';') rows++;
        }
        return (rows, inAll / rows);
    }
}
