using System.Diagnostics;
using System.Globalization;
using StatsDirect.Formulas;
using StatsDirect.Formulas.Tests;

// The formula engine's tests. Run the built program; it needs nothing but the text files beside it.
//   FORMULA_TEST_FILES=<folder>   also opens every workbook reply (*.json, as the app's reader writes them) in the folder,
//                                  checks the saved results against the engine's own, and prints what it found.
//                                  A formula for which a reply names no region is an ordinary one, as in the reader's
//                                  replies; FORMULA_TEST_PLAIN=dynamic reads it as a dynamic array formula instead (for
//                                  files whose formulas were all entered that way).
//   FORMULA_TEST_DIFF=<file>      instead of the tests: works out every formula of one workbook reply afresh and lists each
//                                  result that is not the file's saved result, to the last digit (this engine beside Excel,
//                                  when Excel saved the workbook).
//                                  FORMULA_TEST_ALLOW=<share> passes numbers that differ by no more than that share.
//   FORMULA_TEST_ASK=<file>       instead of the tests: builds a small workbook from the file's lines and prints what the
//                                  engine makes of it. A line is a cell, a tab and its content (a formula starts with =, a
//                                  number is a number, anything else is text); "ordinary", "dynamic" or "fixed 3x1" before the
//                                  formula says how a file would have held it, and "saved <value>" after it gives the
//                                  file's result. A line that is only ? calculates and prints every formula cell.
//   FORMULA_TEST_TYPED=<file>     instead of the tests: takes each line of the file as a typed formula without its = and writes,
//                                  to <file>.out, what a workbook would hold of it as an ordinary and as a dynamic array
//                                  formula, a tab between them; - for one that is not taken.
//   FORMULA_TEST_TABLE=<file>     instead of the tests: writes the table of functions that the page checks typed formulas by
//                                  (Grid/formula-functions.json).
//   FORMULA_TEST_PART=2/6         runs every sixth test, from the second on, and writes which functions those tests cover: six
//                                  programs beside one another run them all (FORMULA_TEST_COVERED=<file> then looks at
//                                  the checked list with what all of them wrote). FORMULA_TEST_TIMES=1 writes each test's time.
//   FORMULA_TEST_REGION=<name>    runs under that region's rules (de-DE writes 1.5 as 1,5). The engine must give the same
//                                  answers under every region: it reads and writes numbers its own way.

if (Environment.GetEnvironmentVariable("FORMULA_TEST_TABLE") is { Length: > 0 } tableFile) { File.WriteAllText(tableFile, EntryTests.PageTable()); return 0; }
if (Environment.GetEnvironmentVariable("FORMULA_TEST_TYPED") is { Length: > 0 } typedFile) return EntryTests.Write(typedFile);
if (Environment.GetEnvironmentVariable("FORMULA_TEST_ASK") is { Length: > 0 } askFile) return Ask.Run(askFile);
if (Environment.GetEnvironmentVariable("FORMULA_TEST_DIFF") is { Length: > 0 } diffFile)
    return Differential.Run(diffFile, double.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_ALLOW"), NumberStyles.Float, CultureInfo.InvariantCulture, out double allow) ? allow : 0);

if (Environment.GetEnvironmentVariable("FORMULA_TEST_REGION") is { Length: > 0 } region)
    CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = new CultureInfo(region);
Console.WriteLine($"The region is {CultureInfo.CurrentCulture.Name}, which writes 1.5 as {1.5}; the system's language data is {(TextOrder.Linguistic ? "there" : "not there")}.");
Reference.Load(AppContext.BaseDirectory);
Console.WriteLine($"{Reference.Count} reference values from R, worked out from {Reference.X.Count} rows of data.");

var clock = Stopwatch.StartNew();
// FORMULA_TEST_REVIEW=1 runs the cases of the review alone.
if (Environment.GetEnvironmentVariable("FORMULA_TEST_REVIEW") is { Length: > 0 })
{
    ReviewTests.All();
    Console.WriteLine($"{T.Passed} tests passed, {T.FailedCount} failed; {T.Checks} comparisons in {clock.Elapsed.TotalSeconds:0.0} s.");
    return T.FailedCount == 0 ? 0 : 1;
}
if (Environment.GetEnvironmentVariable("FORMULA_TEST_COVERED") is { Length: > 0 } coveredFile)
{
    foreach (string line in File.ReadLines(coveredFile))
        if (line.StartsWith("COVERED ", StringComparison.Ordinal)) T.Covers(line[8..]);
    T.Run("the checked list is exactly what the tests cover", CheckedFunctions.Check);
    Console.WriteLine($"{T.Passed} tests passed, {T.FailedCount} failed; {T.Checks} comparisons in {clock.Elapsed.TotalSeconds:0.0} s.");
    return T.FailedCount == 0 ? 0 : 1;
}
EngineTests.All();
ExcelTests.All();
KindTests.All();
FunctionTests.All();
RandomTests.All();
LongTableTests.All();
WholeColumnTests.All();
EdgeTests.All();
ListTests.All();
HandedOnTests.All();
StoredAsTests.All();
FootprintTests.All();
BesideTests.All();
NumberTests.All();
MiddleTests.All();
TotalTests.All();
WeighingTests.All();
CompanyTests.All();
MatrixTests.All();
MoneyTests.All();
LossTests.All();
ExactListTests.All();
SubtotalTests.All();
EntryTests.All();
SoundTests.All();
LambdaTests.All();
NameTests.All();
GroupingTests.All();
TextOrderTests.All();
WindowsTextTests.All();
JoinedTextTests.All();
RegexTests.All();
RegionTextTests.All();
XmlTests.All();
EtsTests.All();
StructureTextTests.All();
StructureTests.All();
SessionTests.All();
ReviewTests.All();
RealFiles.All(Environment.GetEnvironmentVariable("FORMULA_TEST_FILES"));
T.RunLater();
if (T.InParts) Console.WriteLine("COVERED " + string.Join(' ', T.Covered));
else T.Run("the checked list is exactly what the tests cover", CheckedFunctions.Check);
// Of everything that was worked out above, in every part.
if (Calculator.Miscounted is { } miscounted)
{
    T.FailedCount++;
    Console.WriteLine($"FAIL  each look at a formula finds the choices it made at first: {miscounted}");
}

Console.WriteLine();
Console.WriteLine("Largest difference from a reference value, as a share of it:");
foreach (var (group, worst) in T.Largest) Console.WriteLine($"  {worst.ToString("0.0E+00", CultureInfo.InvariantCulture),9}  {group}");
Console.WriteLine();
Console.WriteLine($"{T.Passed} tests passed, {T.FailedCount} failed; {T.Checks} comparisons in {clock.Elapsed.TotalSeconds:0.0} s.");
return T.FailedCount == 0 ? 0 : 1;

namespace StatsDirect.Formulas.Tests
{
    /// <summary>A small workbook from a text file, and what the engine makes of it (FORMULA_TEST_ASK).</summary>
    static class Ask
    {
        public static int Run(string path)
        {
            var b = new Book();
            var formulas = new List<string>();
            // With FORMULA_TEST_SLIGHT set, a ~ after the formula says that the last figure of its result may be another in Excel. With FORMULA_TEST_LOOKS=n
            // the first n looks follow at that number, each with what the formula gives in it (Weighing.cs).
            bool loading = false, slights = Environment.GetEnvironmentVariable("FORMULA_TEST_SLIGHT") is { Length: > 0 };
            int looks = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_LOOKS"), out int most) ? most : 0;
            foreach (string raw in File.ReadLines(path))
            {
                string line = raw.TrimEnd();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                if (line == "?")
                {
                    if (loading) { b.W.EndLoad(); loading = false; Console.WriteLine($"differences at opening: {b.W.VerifySaved().Count}"); }
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    b.Calc();
                    Console.WriteLine($"worked out in {clock.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture)} ms");
                    foreach (string cell in formulas)
                    {
                        var state = b.State(cell);
                        var (r, c) = Book.At(cell);
                        var size = b.S.GetSpillSize(r, c);
                        Console.WriteLine($"{cell,-6} {Book.Show(b.V(cell)),-44} {(state.Usable ? "usable" : state.Held ? "on hold" : "viewing only")}" +
                            (size is { } s ? $", fills {s.Rows}x{s.Cols}" : "") + $"   {b.S.GetFormula(r, c)}" + (slights && (b.S.Columns[c]!.Flags![r] & (byte)CellFlags.Slight) != 0 ? "   ~" : ""));
                        for (int look = 1; look <= looks; look++) Console.WriteLine($"         {look,2}  {Book.Show(b.W.Calc.InLook(look, b.S, r, c))}");
                    }
                    Console.WriteLine();
                    continue;
                }
                int tab = line.IndexOf('\t');
                if (tab < 0) { Console.WriteLine("not understood: " + line); continue; }
                string at = line[..tab].Trim(), content = line[(tab + 1)..].Trim();
                var kind = FormulaKind.Dynamic;
                int rows = 1, cols = 1;
                bool fromFile = false;
                if (content.StartsWith("ordinary ")) { kind = FormulaKind.Ordinary; content = content[9..].Trim(); fromFile = true; }
                else if (content.StartsWith("dynamic ")) { content = content[8..].Trim(); fromFile = true; }
                else if (content.StartsWith("fixed "))
                {
                    kind = FormulaKind.Fixed; content = content[6..].Trim();
                    int space = content.IndexOf(' '), x = content.IndexOf('x');
                    rows = int.Parse(content[..x]); cols = int.Parse(content[(x + 1)..space]); content = content[space..].Trim();
                    fromFile = true;
                }
                if (!content.StartsWith('='))
                {
                    if (double.TryParse(content, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) b.Set(at, number);
                    else if (content is "TRUE" or "FALSE") b.Set(at, content == "TRUE");
                    else b.Set(at, content.Trim('"'));
                    continue;
                }
                int savedAt = content.IndexOf(" saved ", StringComparison.Ordinal);
                if (!formulas.Contains(at)) formulas.Add(at);
                if (savedAt < 0 && !fromFile) { b.F(at, content); continue; }
                if (!loading) { b.W.BeginLoad(); loading = true; }
                var (row, col) = Book.At(at);
                Value saved = default;
                if (savedAt >= 0)
                {
                    string text = content[(savedAt + 7)..].Trim();
                    content = content[..savedAt];
                    saved = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? Value.Num(n)
                        : Value.TryParseError(text, out var code) ? Value.Err(code) : Value.Str(text.Trim('"'));
                }
                b.S.LoadFormula(row, col, content, saved, savedAt >= 0, held: false, kind, rows, cols);
            }
            return 0;
        }
    }

    /// <summary>The engine's checked list against what the tests say they cover.</summary>
    static class CheckedFunctions
    {
        public static void Check()
        {
            var known = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var isChecked = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, vouched) in Workbook.Functions)
            {
                known.Add(name);
                if (vouched) isChecked.Add(name);
            }
            var unknown = T.Covered.Where(name => !known.Contains(name)).ToList();
            T.True(unknown.Count == 0, "the tests name functions the engine does not have: " + string.Join(" ", unknown));

            var missing = T.Covered.Where(name => !isChecked.Contains(name)).ToList();
            var extra = isChecked.Where(name => !T.Covered.Contains(name)).ToList();
            if (missing.Count > 0 || extra.Count > 0)
            {
                Console.WriteLine("The checked list should read:");
                var line = new System.Text.StringBuilder("        ");
                foreach (string name in T.Covered)
                {
                    if (line.Length + name.Length + 4 > 120) { Console.WriteLine(line.ToString().TrimEnd()); line.Clear().Append("        "); }
                    line.Append('"').Append(name.ToUpperInvariant()).Append("\", ");
                }
                Console.WriteLine(line.ToString().TrimEnd());
            }
            T.True(missing.Count == 0, "covered by the tests but not on the checked list: " + string.Join(" ", missing));
            T.True(extra.Count == 0, "on the checked list without a test that covers them: " + string.Join(" ", extra));

            var viewingOnly = known.Where(name => !isChecked.Contains(name)).ToList();
            Console.WriteLine();
            Console.WriteLine($"{known.Count} function names; {isChecked.Count} on the checked list. The other {viewingOnly.Count} give results for viewing only:");
            Console.WriteLine("  " + string.Join(" ", viewingOnly));
        }
    }

    /// <summary>
    /// This engine beside Excel. The file is a workbook reply as the app's reader writes it for a workbook Excel has
    /// worked out and saved: formulas with Excel's own results. Every formula is worked out here from nothing and
    /// compared with that result: numbers to the last digit, or within the share allowed.
    /// </summary>
    static class Differential
    {
        public static int Run(string path, double allow)
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(path))!;
            var expected = new List<(string Sheet, int Row, int Col, string Kind, string Text, string Formula)>();
            foreach (var sheet in root["sheets"]!.AsArray())
                foreach (var cell in sheet!["cells"]!.AsArray())
                {
                    string formula = (string?)cell!["formula"] ?? "";
                    if (formula.Length == 0) continue;
                    // A formula whose saved result is a text of no length comes marked "savedEmpty": here it is an expected
                    // result like any other, and the mark goes so that the formula is worked out afresh.
                    bool emptyText = (bool?)cell["savedEmpty"] == true;
                    expected.Add(((string)sheet["name"]!, (int)cell["row"]!, (int)cell["col"]!, emptyText ? "text" : (string?)cell["kind"] ?? "", (string?)cell["text"] ?? "", formula));
                    cell["kind"] = "blank";
                    cell["text"] = "";
                    cell.AsObject().Remove("savedEmpty");
                }
            // A formula for which the reply names no region is an ordinary one, as in a file Excel saved;
            // FORMULA_TEST_PLAIN=dynamic reads it as a dynamic array formula instead.
            var plain = Environment.GetEnvironmentVariable("FORMULA_TEST_PLAIN") == "dynamic" ? FormulaKind.Dynamic : FormulaKind.Ordinary;
            var book = ReaderJson.Load(System.Text.Encoding.UTF8.GetBytes(root.ToJsonString()), plain).Workbook;
            book.Recalculate();
            var sheets = book.Sheets.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
            int same = 0, lastDigits = 0, differ = 0, refused = 0, refusedBoth = 0, usable = 0, usableDiffer = 0, pending = 0, pendingUsable = 0;
            var lines = new List<string>();
            foreach (var e in expected)
            {
                Value here = sheets[e.Sheet].GetValue(e.Row, e.Col);
                string shown = Plain(here);
                if (e.Kind == "pending")
                {
                    // Excel itself never finished this one (a function that waits for a service, or one it runs out of
                    // resources on): there is nothing to compare. It should not be a result this engine stands by.
                    pending++;
                    if (sheets[e.Sheet].IsUsable(e.Row, e.Col)) { pendingUsable++; lines.Add($"  Excel has no answer  {e.Sheet + "!" + Place(e.Row, e.Col),-12} ={e.Formula}   here {shown}   [USABLE]"); }
                    continue;
                }
                if (e.Kind == "refused")
                {
                    refused++;
                    if (here.IsError) refusedBoth++;
                    else lines.Add($"  refused there  {e.Sheet,-5} ={e.Formula}   here {shown}");
                    continue;
                }
                bool equal;
                string note = "";
                switch (e.Kind)
                {
                    case "number":
                    {
                        double want = double.Parse(e.Text, NumberStyles.Float, CultureInfo.InvariantCulture);
                        // The list may hold its numbers at fifteen significant figures.
                        equal = here.Kind == ValueKind.Number && (here.Number == want || Value.To15(here.Number) == want);
                        if (!equal && here.Kind == ValueKind.Number)
                        {
                            double share = Math.Abs(here.Number - want) / Math.Max(Math.Abs(here.Number), Math.Abs(want));
                            if (share <= allow) { equal = true; lastDigits++; same--; }
                            else note = $"   (apart by {share.ToString("0.0E+00", CultureInfo.InvariantCulture)} of it)";
                        }
                        break;
                    }
                    case "boolean": equal = here.Kind == ValueKind.Boolean && here.Boolean == (e.Text == "TRUE"); break;
                    case "text":
                        equal = here.Kind == ValueKind.Text && here.Text == e.Text;
                        // Complex numbers are text: two that differ are compared as numbers, each part against the
                        // size of the whole number.
                        if (!equal && allow > 0 && here.Kind == ValueKind.Text && ComplexShare(e.Text, here.Text) is double apart)
                        {
                            if (apart <= allow) { equal = true; lastDigits++; same--; }
                            else note = $"   (apart by {apart.ToString("0.0E+00", CultureInfo.InvariantCulture)} of it)";
                        }
                        break;
                    case "error": equal = here.Kind == ValueKind.Error && Value.ErrorText(here.Error) == e.Text; break;
                    default: equal = here.Kind == ValueKind.Empty || (here.Kind == ValueKind.Text && here.Text.Length == 0); break;
                }
                // Whether the engine stands by its result: one it gives for viewing only may differ.
                bool sure = sheets[e.Sheet].IsUsable(e.Row, e.Col);
                if (sure) usable++;
                if (equal) { same++; continue; }
                differ++;
                if (sure) usableDiffer++;
                string there = e.Kind switch { "text" => "\"" + e.Text + "\"", "blank" or "" => "(nothing)", _ => e.Text };
                string standing = sure ? "USABLE" : here.Kind == ValueKind.Error && here.Error == ErrorCode.Unsupported ? "not calculated" : "viewing only";
                lines.Add($"  {e.Sheet + "!" + Place(e.Row, e.Col),-12} ={e.Formula}   there {there}   here {shown}{note}   [{standing}]");
            }
            Console.WriteLine($"{expected.Count} formulas in {Path.GetFileName(path)}: {same} the same to fifteen figures, {lastDigits} within {allow.ToString("0.#E+00", CultureInfo.InvariantCulture)}, {differ} differ; " +
                              $"{refused} refused there as written ({refusedBoth} of them an error here too).");
            Console.WriteLine($"Of the results this engine stands by ({usable}), {usableDiffer} differ.");
            if (pending > 0) Console.WriteLine($"Excel gave no answer to {pending} more formulas; this engine stands by a result for {pendingUsable} of them.");
            if (book.NotCalculated.Count > 0) Console.WriteLine("not calculated here: " + string.Join(", ", book.NotCalculated));
            foreach (string line in lines) Console.WriteLine(line);
            return 0;
        }

        /// <summary>How far two complex numbers written as text are apart, as a share of the larger; null when either is not complex text.</summary>
        static double? ComplexShare(string a, string b)
        {
            static bool Complex(string s) => s.Length > 0 && s[^1] is 'i' or 'j';
            if (!Complex(a) && !Complex(b)) return null;
            if (!FunctionTable.ToComplex(Value.Str(a), out var x, out _) || !FunctionTable.ToComplex(Value.Str(b), out var y, out _)) return null;
            double size = Math.Max(Math.Sqrt(x.Re * x.Re + x.Im * x.Im), Math.Sqrt(y.Re * y.Re + y.Im * y.Im));
            if (size == 0 || !double.IsFinite(size)) return null;
            return Math.Max(Math.Abs(x.Re - y.Re), Math.Abs(x.Im - y.Im)) / size;
        }

        static string Place(int row, int col)
        {
            string letters = "";
            for (int c = col + 1; c > 0; c = (c - 1) / 26) letters = (char)('A' + (c - 1) % 26) + letters;
            return letters + (row + 1).ToString(CultureInfo.InvariantCulture);
        }

        static string Plain(Value v) => v.Kind switch
        {
            ValueKind.Empty => "(nothing)",
            ValueKind.Number => v.Number.ToString("R", CultureInfo.InvariantCulture),
            ValueKind.Text => "\"" + v.Text + "\"",
            ValueKind.Boolean => v.Boolean ? "TRUE" : "FALSE",
            ValueKind.Error => Value.ErrorText(v.Error),
            _ => v.ToString(),
        };
    }

    /// <summary>
    /// Workbooks as the app's reader hands them over. Each is loaded, the formulas that came without a result are worked
    /// out, and every saved result is compared with the engine's own.
    /// </summary>
    static class RealFiles
    {
        public static void All(string? folder)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                Console.WriteLine("FORMULA_TEST_FILES is not set: no workbook files were opened.");
                return;
            }
            Console.WriteLine();
            Console.WriteLine($"Workbook replies in {folder}:");
            Console.WriteLine($"A formula without a region is read as {(Plain == FormulaKind.Dynamic ? "a dynamic array formula" : "an ordinary formula")}.");
            Console.WriteLine("    cells  formulas  kinds   load ms  check ms  confirmed  viewing  held  errors  differ  second look  file");
            foreach (string path in Directory.GetFiles(folder, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                T.Run("workbook " + Path.GetFileName(path), () => One(path));
        }

        static readonly FormulaKind Plain =
            string.Equals(Environment.GetEnvironmentVariable("FORMULA_TEST_PLAIN"), "dynamic", StringComparison.OrdinalIgnoreCase) ? FormulaKind.Dynamic : FormulaKind.Ordinary;

        static void One(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            var watch = Stopwatch.StartNew();
            var report = ReaderJson.Load(bytes, Plain);
            double loadMs = watch.Elapsed.TotalMilliseconds;
            var book = report.Workbook;
            watch.Restart();
            book.Recalculate();
            var differences = book.VerifySaved();
            double checkMs = watch.Elapsed.TotalMilliseconds;

            int confirmed = 0, viewing = 0, held = 0, errors = 0, formulas = 0;
            int[] ofKind = new int[4];
            bool random = false;
            foreach (var sheet in book.Sheets)
                for (int c = 0; c < sheet.ColumnCount; c++)
                    for (int r = 0; r < sheet.RowCount; r++)
                    {
                        if (!sheet.HasFormula(r, c)) continue;
                        formulas++;
                        ofKind[(int)sheet.GetFormulaKind(r, c)!.Value]++;
                        if (!random && sheet.GetFormula(r, c)!.Contains("RAND", StringComparison.OrdinalIgnoreCase)) random = true;
                        var state = sheet.GetState(r, c);
                        if (state.Held) held++;
                        else if (state.Preview) viewing++;
                        else if (sheet.GetValue(r, c).IsError) errors++;
                        else confirmed++;
                    }
            Console.WriteLine($"{report.Cells,9}{report.Formulas,10}{book.FormulaDefinitionCount,7}{loadMs,10:0.0}{checkMs,10:0.0}{confirmed,11}{viewing,9}{held,6}{errors,8}{differences.Count,8}{book.ConfirmedAsRounding,13}  {Path.GetFileName(path)}");
            if (ofKind[(int)FormulaKind.Dynamic] + ofKind[(int)FormulaKind.Fixed] + ofKind[(int)FormulaKind.NotRead] > 0 && Plain == FormulaKind.Ordinary)
                Console.WriteLine($"           formulas: {ofKind[(int)FormulaKind.Ordinary]} ordinary, {ofKind[(int)FormulaKind.Dynamic]} dynamic array, " +
                                  $"{ofKind[(int)FormulaKind.Fixed]} old array, {ofKind[(int)FormulaKind.NotRead]} not read");
            if (report.UnknownKinds.Count > 0) Console.WriteLine("           kinds of cell not known: " + string.Join(", ", report.UnknownKinds));
            if (book.NotCalculated.Count > 0) Console.WriteLine("           not calculated here: " + string.Join(", ", book.NotCalculated));
            foreach (var d in differences.Take(4))
                Console.WriteLine($"           {d.Sheet.Name}!{Name(d.Row, d.Col)} ={d.Sheet.GetFormula(d.Row, d.Col)}  " +
                                  (d.AtRow == d.Row && d.AtCol == d.Col ? "" : $"in {Name(d.AtRow, d.AtCol)} ") + $"saved {Book.Show(d.Saved)}, here {Book.Show(d.Local)}");
            T.Same(formulas, report.Formulas, "formula cells found on the sheets");
            T.Same(book.VerifySaved().Count, 0, "a second check finds nothing new");
            // The app hands the cells over in memory: that way of opening must give the very same workbook.
            if (!report.Date1904)
            {
                var (handed, same) = SessionTests.BuilderAgainstJson(bytes, Plain);
                T.Same(handed, report.Formulas, "formulas handed over in memory");
                // RAND and RANDBETWEEN give every workbook its own numbers, so two openings of such a file cannot be compared.
                T.True(same || random, "the cells handed over in memory give the same results and marks as the JSON");
            }
        }

        static string Name(int row, int col)
        {
            string letters = "";
            for (int c = col + 1; c > 0; c = (c - 1) / 26) letters = (char)('A' + (c - 1) % 26) + letters;
            return letters + (row + 1).ToString(CultureInfo.InvariantCulture);
        }
    }
}
