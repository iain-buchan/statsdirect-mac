using System.Globalization;
using System.Text.RegularExpressions;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// What must hold for every function, whatever its answer is.
///
/// - A result is for use only where it does not turn on a cell that is for viewing only: with such a cell among what a
///   formula names, a result that stays for use must stay the same whatever that cell holds.
/// - A function reads the cells it is given and no others: the same formula gives the same with its ranges put
///   elsewhere, each with other numbers and errors all round it.
/// - What an index or a kept answer gives is what the cells give one by one: a count over a long column is the sum of
///   the counts over its parts.
///
/// The formulas are those that Excel was asked (excel-lists.txt, excel-edges.txt), so every function is among them.
/// </summary>
static partial class SoundTests
{
    public static void All()
    {
        T.RunLong("every function: no result is for use that turns on a cell for viewing only", () => { ForUse("excel-lists.txt"); ForUse("excel-edges.txt"); });
        T.Run("every function reads the cells it is given and no others", () => { Elsewhere("excel-lists.txt"); Elsewhere("excel-edges.txt"); });
        T.Run("what is kept for long ranges changes no answer, whatever else the worksheets hold", () => { Kept("excel-lists.txt"); Kept("excel-edges.txt"); });
        T.Run("conditional totals are what the cells give one by one, with an index and without", ConditionalTotals);
        T.Run("long columns: no answer is for use that turns on a cell for viewing only", LongColumns);
        T.Run("a count over a long column is the sum of the counts over its parts", Parts);
        T.Run("several tests on worksheets of different length", DifferentLengths);
        T.Run("neither a result nor its standing hangs on how far a worksheet has been used", UsedPart);
        T.Run("windows of many rows follow a change in any of them", Windows);
        T.Run("totals that leave hidden rows out, over a cell for viewing only", HiddenAndUnsure);
        T.Run("what an array formula that is not calculated keeps from its neighbours", Neighbours);
        T.Run("dates, fractions and brackets in text, for every day of two years", EveryDay);
        T.Run("the t distribution far out and samples of two, as R has them", FarOut);
    }

    /// <summary>The cells, names and formulas of a file of Excel's answers; of a file with several worksheets the first.</summary>
    static (Workbook Book, Sheet Sheet, List<(int Row, int Col)> Cells, List<string> Formulas) Load(string file)
    {
        var book = new Workbook();
        Sheet? sheet = file == "excel-lists.txt" ? book.AddSheet("S1") : null;
        sheet?.SetHiddenRows([], false);
        var cells = new List<(int, int)>();
        var formulas = new List<string>();
        var names = new List<(string Name, string RefersTo)>();
        int sheets = 0;
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, file)))
        {
            if (line[0] == '#') continue;
            string[] parts = line.Split('\t');
            if (parts[0] == "name") names.Add((parts[1], parts[2]));
            else if (parts[0] == "sheet") { var added = book.AddSheet(parts[1]); added.SetHiddenRows([], false); if (sheets++ == 0) sheet = added; }
            else if (parts[0] is "area" or "run" || sheets > 1) continue;
            else if (char.IsAsciiDigit(parts[0][0])) formulas.Add(parts[1]);
            else
            {
                var (row, col) = Book.At(parts[0]);
                if (parts[1][0] == '=') sheet!.SetFormula(row, col, parts[1]);
                else { sheet!.SetValue(row, col, EdgeTests.Read(parts[1])); cells.Add((row, col)); }
            }
        }
        foreach (var (name, refersTo) in names) book.DefineName(name, "=" + refersTo);
        return (book, sheet!, cells, formulas);
    }

    /// <summary>The formulas by turns as an ordinary formula and as an array formula, beside a cell that is for viewing only: each cell of the worksheet in turn, of a long column the first, the last and some between.</summary>
    static void ForUse(string file)
    {
        var (book, sheet, all, formulas) = Load(file);
        var cells = all.GroupBy(c => c.Col).SelectMany(c => c.Where((_, i) => i < 12 || i >= c.Count() - 2 || i % 997 == 0)).ToList();
        const int Column = 900, Given = 899;
        var asked = new List<(int Row, int Col, string Formula)>();
        for (int i = 0; i < formulas.Count; i++)
        {
            // Four that group whole columns, a fifth of a second each: LongColumns asks their functions.
            if (formulas[i].Contains("R:R", StringComparison.Ordinal)) continue;
            var kind = i % 2 == 0 ? FormulaKind.Ordinary : FormulaKind.Fixed;
            // An ordinary formula stands in one of the first five rows, where a range has a cell in its own row.
            int n = asked.Count, row = kind == FormulaKind.Ordinary ? n % 5 : 20 + n / 40, col = kind == FormulaKind.Ordinary ? Column + 60 + n / 5 : Column + n % 40;
            if (kind == FormulaKind.Fixed) sheet.SetFormula(row, col, "=" + formulas[i], kind, 1, 1); else sheet.SetFormula(row, col, "=" + formulas[i], kind);
            asked.Add((row, col, formulas[i]));
        }
        book.Recalculate();
        Value[] others = [Value.Num(123456.5), Value.Num(-3), Value.Num(1), Value.Str("zzz"), Value.Str("12"), Value.Str(""), Value.Bool(true), Value.Err(ErrorCode.NA)];
        var turns = new Turns(asked.Count);
        var wrong = new List<string>();
        foreach (var (row, col) in cells)
        {
            Value was = sheet.GetValue(row, col);
            sheet.SetValue(0, Given, was);
            sheet.SetFormula(row, col, "=IF(BESSELJ(1,0)>0,$" + Name(Given) + "$1,0)");
            book.Recalculate();
            T.True(!sheet.IsUsable(row, col), $"{Name(col)}{row + 1} is for viewing only");
            turns.Begin(was);
            foreach (var other in (Value[])[was, .. others])
            {
                if (!ReferenceEquals(other.Text, was.Text) || other.Kind != was.Kind || !other.Number.Equals(was.Number)) { sheet.SetValue(0, Given, other); book.Recalculate(); }
                for (int i = 0; i < asked.Count; i++)
                    if (turns.Look(i, other, sheet.GetValue(asked[i].Row, asked[i].Col), sheet.IsUsable(asked[i].Row, asked[i].Col)) is { } fault)
                        wrong.Add($"={asked[i].Formula} {fault}, with {Name(col)}{row + 1} for viewing only");
            }
            sheet.SetValue(row, col, was);
        }
        T.Note($"{file}: {asked.Count} formulas, {cells.Count} cells for viewing only in turn, {turns.ForUse} results that stayed for use; {wrong.Count} turn on such a cell.");
        if (Environment.GetEnvironmentVariable("SOUND_DIFFERENCES") is { Length: > 0 } to) File.AppendAllLines(to, wrong);
        T.True(wrong.Count == 0, $"{wrong.Count} results: " + string.Join("; ", wrong.Take(8)));
    }

    /// <summary>
    /// What each formula gives while a cell for viewing only holds one value after another. Whichever of these values it is that
    /// leaves the result for use, no other may change it: a cell that is passed over for what it holds (text in a sum) is one the
    /// result turns on all the same.
    /// </summary>
    sealed class Turns(int formulas)
    {
        readonly Value[] result = new Value[formulas], held = new Value[formulas];
        readonly bool[] seen = new bool[formulas], differ = new bool[formulas], used = new bool[formulas];
        public long ForUse;

        public void Begin(in Value was) => Array.Clear(seen);

        public string? Look(int i, in Value holds, in Value now, bool usable)
        {
            if (usable) ForUse++;
            if (!seen[i]) { (seen[i], differ[i], used[i], result[i], held[i]) = (true, false, usable, now, holds); return null; }
            bool same = now.Kind == result[i].Kind && (now.IsText ? now.Text == result[i].Text : now.Number.Equals(result[i].Number));
            bool before = differ[i] && used[i];
            differ[i] |= !same;
            used[i] |= usable;
            return differ[i] && used[i] && !before ? $"gives {Book.Show(result[i])} when a cell holds {Book.Show(held[i])}, and {Book.Show(now)} when it holds {Book.Show(holds)}, and one of its results is for use" : null;
        }
    }

    static string Name(int col)
    {
        string name = "";
        for (int n = col + 1; n > 0; n = (n - 1) / 26) name = (char)('A' + (n - 1) % 26) + name;
        return name;
    }

    /// <summary>A cell or a range, outside text in quotation marks.</summary>
    [GeneratedRegex("\"(?:[^\"]|\"\")*\"|(?<![A-Za-z0-9_.!'$:\\]])\\$?(?<c0>[A-Z]{1,3})\\$?(?<r0>[0-9]+)(?::\\$?(?<c1>[A-Z]{1,3})\\$?(?<r1>[0-9]+))?(?![A-Za-z0-9_.(!:])")]
    private static partial Regex References();

    // Functions whose answer turns on where a reference stands, or that are asked for cells they were not given; whole columns and rows.
    [GeneratedRegex("@|_xleta\\.(ROW|COLUMN)|\\b(ANCHORARRAY|ROW|COLUMN|CELL|OFFSET|INDIRECT|ADDRESS|FORMULATEXT|ISFORMULA|SHEET|SHEETS|AREAS|RAND|RANDBETWEEN|RANDARRAY|NOW|TODAY)\\(|:[A-Z]*\\(|\\):|[0-9)] +[A-Z(]|![A-Z$]|\\[|#| : |[A-Z]:\\$?[A-Z]+(?![A-Z0-9(])|[^A-Z0-9$][0-9]+:\\$?[0-9]")]
    private static partial Regex Placed();

    /// <summary>LOOKUP with fewer results than places reads on below them, and so does SUMIF with a smaller range to add: as in Excel.</summary>
    static bool ReadsOn(string formula) => formula.Contains("LOOKUP(", StringComparison.Ordinal) || formula.Contains("SUMIF(", StringComparison.Ordinal) || formula.Contains("AVERAGEIF(", StringComparison.Ordinal);

    static void Elsewhere(string file)
    {
        var (book, sheet, _, formulas) = Load(file);
        book.Recalculate();
        var moved = book.AddSheet("Moved");
        var given = book.AddSheet("Given");
        given.SetHiddenRows([], false);
        var there = new Dictionary<string, string>(StringComparer.Ordinal);
        int next = 3;
        string Island(Match m)
        {
            if (!m.Groups["c0"].Success) return m.Value;
            string key = m.Value.Replace("$", "");
            if (there.TryGetValue(key, out string? at)) return at;
            var (row0, col0) = Book.At(m.Groups["c0"].Value + m.Groups["r0"].Value);
            var (row1, col1) = m.Groups["c1"].Success ? Book.At(m.Groups["c1"].Value + m.Groups["r1"].Value) : (row0, col0);
            (row0, row1, col0, col1) = (Math.Min(row0, row1), Math.Max(row0, row1), Math.Min(col0, col1), Math.Max(col0, col1));
            int rows = row1 - row0 + 1, cols = col1 - col0 + 1;
            if (rows > 400 || cols > 60) return there[key] = "";
            // Numbers all round it, and errors round those; the empty cells of it stay empty.
            for (int r = -2; r < rows + 2; r++)
                for (int c = -2; c < cols + 2; c++)
                {
                    bool inside = r >= 0 && r < rows && c >= 0 && c < cols;
                    Value v = inside ? sheet.GetValue(row0 + r, col0 + c) : r >= -1 && r <= rows && c >= -1 && c <= cols ? Value.Num(98765.25) : Value.Err(ErrorCode.NA);
                    if (!v.IsEmpty) given.SetValue(3 + r, next + c, v);
                }
            string name = "Given!" + Name(next) + "4" + (m.Groups["c1"].Success ? ":" + Name(next + cols - 1) + (rows + 3) : "");
            next += cols + 5;
            return there[key] = name;
        }
        var asked = new List<(int Row, int Col, string Formula, string Text)>();
        foreach (string formula in formulas)
        {
            if (Placed().IsMatch(formula) || next > 15_000) continue;
            string text = References().Replace(formula, Island);
            if (text == formula || References().Matches(formula).Any(m => m.Groups["c0"].Success && there[m.Value.Replace("$", "")].Length == 0) || ReadsOn(formula)) continue;
            int n = asked.Count;
            asked.Add((3 * (n / 2000), 3 * (n % 2000), formula, text));
        }
        const int Beside = 1500;
        foreach (var (row, col, formula, text) in asked)
        {
            sheet.SetFormula(Beside + row, 1000 + col, "=" + formula, FormulaKind.Fixed, 2, 2);
            moved.SetFormula(row, col, "=" + text, FormulaKind.Fixed, 2, 2);
        }
        book.Recalculate();
        var wrong = new List<string>();
        int numbers = 0;
        foreach (var (row, col, formula, text) in asked)
            for (int k = 0; k < 4; k++)
            {
                Value first = sheet.GetValue(Beside + row + k / 2, 1000 + col + k % 2), second = moved.GetValue(row + k / 2, col + k % 2);
                if (first.IsNumber) numbers++;
                if (first.Kind == second.Kind && (first.IsText ? first.Text == second.Text : first.Number.Equals(second.Number)) &&
                    sheet.IsUsable(Beside + row + k / 2, 1000 + col + k % 2) == moved.IsUsable(row + k / 2, col + k % 2)) continue;
                wrong.Add($"={formula}: {Book.Show(first)}; as ={text}: {Book.Show(second)}");
                break;
            }
        T.Note($"{file}: {asked.Count} of {formulas.Count} formulas with their ranges put elsewhere ({there.Count} ranges), {numbers} numbers; {wrong.Count} give something else.");
        if (Environment.GetEnvironmentVariable("SOUND_DIFFERENCES") is { Length: > 0 } to) File.AppendAllLines(to, wrong);
        T.True(wrong.Count == 0, $"{wrong.Count} formulas: " + string.Join("; ", wrong.Take(8)));
    }

    /// <summary>
    /// Every formula as it is worked out for short ranges, cell by cell, and with an index, an order and kept answers made for
    /// its ranges, as for long ones. So also with each of its ranges on a worksheet of its own that holds nothing else, where
    /// rows and columns at the end of a range may never have been used: once with the values of the lists, and once with the
    /// last column and the last rows of each range left empty, beside the same with a number far from the range.
    /// </summary>
    static void Kept(string file)
    {
        var (book, sheet, _, formulas) = Load(file);
        book.Recalculate();
        const int Column = 900;
        var asked = new List<(int Row, int Col, string Formula, bool Moves)>();
        var same = new OwnSheets(book, sheet, "Own", thin: false, far: false);
        var thin = new OwnSheets(book, sheet, "Thin", thin: true, far: false);
        var wide = new OwnSheets(book, sheet, "Wide", thin: true, far: true);
        for (int i = 0; i < formulas.Count; i++)
        {
            if (formulas[i].Contains("R:R", StringComparison.Ordinal)) continue;
            int row = asked.Count % 40, col = Column + asked.Count / 40;
            sheet.SetFormula(row, col, "=" + formulas[i], FormulaKind.Fixed, 1, 1);
            bool moves = !Placed().IsMatch(formulas[i]) && !ReadsOn(formulas[i]) && same.Set(row, col, formulas[i]);
            if (moves) { thin.Set(row, col, formulas[i]); wide.Set(row, col, formulas[i]); }
            asked.Add((row, col, formulas[i], moves));
        }
        book.Recalculate();
        var before = Answers(sheet);
        var emptied = Answers(wide.Sheet);
        var wrong = new List<string>();
        Look("on a worksheet of their own", same.Sheet, before);
        Look("partly empty on a worksheet of their own", thin.Sheet, emptied);
        RangeCache.KeepAlways(true);
        try
        {
            for (int turn = 0; turn < 2; turn++)
            {
                book.Recalculate();
                Look("as if they were long", sheet, before);
                Look("as if they were long, on a worksheet of their own", same.Sheet, before);
                Look("as if they were long, partly empty on a worksheet of their own", thin.Sheet, emptied);
                Look("as if they were long, partly empty", wide.Sheet, emptied);
            }
        }
        finally { RangeCache.KeepAlways(false); }
        T.Note($"{file}: {asked.Count} formulas with what is kept for long ranges, {asked.Count(a => a.Moves)} of them also with each range on one of {same.Count} worksheets; {wrong.Count} give something else.");
        if (Environment.GetEnvironmentVariable("SOUND_DIFFERENCES") is { Length: > 0 } to) File.AppendAllLines(to, wrong);
        T.True(wrong.Count == 0, $"{wrong.Count} answers: " + string.Join("; ", wrong.Take(8)));

        List<(Value Value, bool ForUse)> Answers(Sheet at) => asked.ConvertAll(a => (at.GetValue(a.Row, a.Col), at.IsUsable(a.Row, a.Col)));
        void Look(string how, Sheet at, List<(Value Value, bool ForUse)> expected)
        {
            for (int i = 0; i < asked.Count; i++)
            {
                if (at != sheet && !asked[i].Moves) continue;
                var (first, forUse) = expected[i];
                Value now = at.GetValue(asked[i].Row, asked[i].Col);
                bool stillForUse = at.IsUsable(asked[i].Row, asked[i].Col);
                if (first.Kind == now.Kind && (first.IsText ? first.Text == now.Text : Near(first.Number, now.Number)) && forUse == stillForUse) continue;
                wrong.Add($"={asked[i].Formula}: {Book.Show(first)}{(forUse ? "" : " for viewing only")}; with its ranges {how}: {Book.Show(now)}{(stillForUse ? "" : " for viewing only")}");
            }
        }
        static bool Near(double a, double b) => a.Equals(b) || Math.Abs(a - b) <= 1e-13 * Math.Max(Math.Abs(a), Math.Abs(b));
    }

    /// <summary>The formulas of a worksheet once more, each of their ranges on a worksheet of its own at the same place.</summary>
    sealed class OwnSheets(Workbook book, Sheet from, string name, bool thin, bool far)
    {
        public readonly Sheet Sheet = book.AddSheet(name);
        readonly Dictionary<string, string> places = new(StringComparer.Ordinal);
        public int Count => places.Count;

        /// <summary>False where one of its ranges is too large.</summary>
        public bool Set(int row, int col, string formula)
        {
            string text = References().Replace(formula, Place);
            if (References().Matches(formula).Any(m => m.Groups["c0"].Success && places[m.Value.Replace("$", "")].Length == 0)) return false;
            Sheet.SetFormula(row, col, "=" + text, FormulaKind.Fixed, 1, 1);
            return true;
        }

        string Place(Match m)
        {
            if (!m.Groups["c0"].Success) return m.Value;
            string key = m.Value.Replace("$", "");
            if (!places.TryGetValue(key, out string? place))
            {
                var (row0, col0) = Book.At(m.Groups["c0"].Value + m.Groups["r0"].Value);
                var (row1, col1) = m.Groups["c1"].Success ? Book.At(m.Groups["c1"].Value + m.Groups["r1"].Value) : (row0, col0);
                (row0, row1, col0, col1) = (Math.Min(row0, row1), Math.Max(row0, row1), Math.Min(col0, col1), Math.Max(col0, col1));
                if (row1 - row0 >= 400 || col1 - col0 >= 60) place = "";
                else
                {
                    var own = book.AddSheet(name + places.Count);
                    own.SetHiddenRows([], false);
                    int lastRow = thin ? row1 - (row1 - row0 + 1) / 3 : row1, lastCol = thin && col1 > col0 ? col1 - 1 : col1;
                    for (int r = row0; r <= lastRow; r++)
                        for (int c = col0; c <= lastCol; c++)
                            if (from.GetValue(r, c) is { IsEmpty: false } v) own.SetValue(r, c, v);
                    if (far) own.SetNumber(row1 + 9, col1 + 9, 999);
                    place = name + places.Count + "!";
                }
                places[key] = place;
            }
            return place + m.Value;
        }
    }

    /// <summary>
    /// COUNTIF, SUMIFS and their kin over small ranges of several rows and columns, some of them never used, beside the sum over
    /// the cells that pass one by one; cell by cell and with everything that is kept for long ranges. (Codex's review of Mac
    /// 1.4.0, finding 1: a range of two columns, of which the second was empty, was searched by the index of the first.)
    /// </summary>
    static void ConditionalTotals()
    {
        object?[] held = [1.0, 2.0, 3.0, 1.0, "x", "X", "1", "", "y", true, null, null, null];
        object?[] added = [10.0, 200.0, 3000.0, 0.5, "n", null, true, 7.0];
        string[] criteria = ["1", "\"1\"", "\"x\"", "\">1\"", "\"<>x\"", "\"\"", "\"=\"", "\"<>\"", "\"<=2\"", "\"<>1\"", "\"y*\"", "TRUE"];
        // Whether a cell passes a test, asked of a cell alone.
        var ask = new Workbook();
        var one = ask.AddSheet("One");
        for (int v = 0; v < held.Length; v++)
        {
            Put(one, v, 0, held[v]);
            for (int c = 0; c < criteria.Length; c++) one.SetFormula(v, c + 1, $"=COUNTIF(A{v + 1},{criteria[c]})");
        }
        ask.Recalculate();
        bool Passes(int v, int c) => one.GetValue(v, c + 1).Number == 1;

        var any = new Random(64);
        int asked = 0, several = 0;
        for (int round = 0; round < 60; round++)
        {
            var book = new Workbook();
            var raw = book.AddSheet("Raw");
            var costs = book.AddSheet("Costs");
            var answers = book.AddSheet("Answers");
            var tested = new int[9, 5];
            var values = new int[9, 5];
            bool[] rawEmpty = [.. Enumerable.Range(0, 5).Select(_ => any.Next(3) == 0)], costEmpty = [.. Enumerable.Range(0, 5).Select(_ => any.Next(5) == 0)];
            int rawRows = 1 + any.Next(9), costRows = 1 + any.Next(9);
            for (int r = 0; r < 9; r++)
                for (int c = 0; c < 5; c++)
                {
                    tested[r, c] = r < rawRows && !rawEmpty[c] ? any.Next(held.Length) : held.Length - 1;
                    values[r, c] = r < costRows && !costEmpty[c] ? any.Next(added.Length) : 5;
                    Put(raw, r, c, held[tested[r, c]]);
                    Put(costs, r, c, added[values[r, c]]);
                }
            var expected = new List<(string Formula, double? Number)>();
            for (int k = 0; k < 120; k++)
            {
                int rows = 1 + any.Next(6), cols = 1 + any.Next(3), what = any.Next(8), tests = what < 3 ? 1 : 1 + any.Next(3);
                if (cols > 1) several++;
                var from = Enumerable.Range(0, tests).Select(_ => (Row: any.Next(9 - rows + 1), Col: any.Next(5 - cols + 1), Test: any.Next(criteria.Length))).ToArray();
                var (row, col) = (any.Next(9 - rows + 1), any.Next(5 - cols + 1));
                string Area(string sheet, int r, int c) => $"{sheet}!{Name(c)}{r + 1}:{Name(c + cols - 1)}{r + rows}";
                string conditions = string.Join(",", from.Select(f => $"{Area("Raw", f.Row, f.Col)},{criteria[f.Test]}"));
                // The values of SUMIF and AVERAGEIF take the shape of the tests, whatever shape they are given.
                string first = any.Next(2) == 0 ? Area("Costs", row, col) : $"Costs!{Name(col)}{row + 1}";
                string formula = what switch
                {
                    0 => $"COUNTIF({conditions})", 1 => $"SUMIF({conditions},{first})", 2 => $"AVERAGEIF({conditions},{first})", 3 => $"COUNTIFS({conditions})",
                    4 => $"SUMIFS({Area("Costs", row, col)},{conditions})", 5 => $"AVERAGEIFS({Area("Costs", row, col)},{conditions})",
                    6 => $"MINIFS({Area("Costs", row, col)},{conditions})", _ => $"MAXIFS({Area("Costs", row, col)},{conditions})",
                };
                int count = 0;
                var taken = new List<double>();
                for (int i = 0; i < rows; i++)
                    for (int j = 0; j < cols; j++)
                    {
                        if (!from.All(f => Passes(tested[f.Row + i, f.Col + j], f.Test))) continue;
                        count++;
                        if (added[values[row + i, col + j]] is double d) taken.Add(d);
                    }
                double? number = what switch
                {
                    0 or 3 => count, 1 or 4 => taken.Sum(), 2 or 5 => taken.Count == 0 ? null : taken.Average(), 6 => taken.Count == 0 ? 0 : taken.Min(), _ => taken.Count == 0 ? 0 : taken.Max(),
                };
                answers.SetFormula(k, 0, "=" + formula);
                expected.Add((formula, number));
            }
            Look("cell by cell");
            RangeCache.KeepAlways(true);
            try { for (int turn = 1; turn <= 3; turn++) Look("with what is kept, time " + turn); }
            finally { RangeCache.KeepAlways(false); }

            void Look(string how)
            {
                book.Recalculate();
                for (int k = 0; k < expected.Count; k++)
                {
                    asked++;
                    Value v = answers.GetValue(k, 0);
                    var (formula, number) = expected[k];
                    T.True(number is double n ? answers.IsUsable(k, 0) && v.IsNumber && Math.Abs(v.Number - n) <= 1e-12 * Math.Abs(n) : v.Error == ErrorCode.Div0,
                        $"={formula} {how}: {Book.Show(v)}; the cells one by one give {(number?.ToString("R", CultureInfo.InvariantCulture) ?? "#DIV/0!")}");
                }
            }
        }
        T.Note($"{asked} conditional totals as the cells give them one by one, {several} formulas of them over several columns.");

        static void Put(Sheet sheet, int row, int col, object? o)
        {
            if (o is double d) sheet.SetNumber(row, col, d); else if (o is bool l) sheet.SetBoolean(row, col, l); else if (o is string s) sheet.SetText(row, col, s);
        }
    }

    const int LongRows = 420;
    static readonly string[] Groups = ["x", "y", "x", "z", "xy", "X", "12", "1,234", "", "a b"];

    /// <summary>
    /// The functions that keep an index, an order or an answer for a long range, each asked twice so that what was kept is
    /// used, over five columns with one cell for viewing only: in each column at its first, its last and two other rows.
    /// </summary>
    static void LongColumns()
    {
        var b = new Book();
        var any = new Random(27);
        for (int r = 0; r < LongRows; r++)
        {
            b.S.SetNumber(r, 0, any.Next(12));
            b.S.SetText(r, 1, Groups[any.Next(5)]);
            b.S.SetNumber(r, 2, any.Next(1000) / 4.0);
            b.S.SetNumber(r, 3, r + 1);
            b.S.SetNumber(r, 4, any.Next(3) + 1);
        }
        string C(char c, char d = ' ') => $"{c}1:{(d == ' ' ? c : d)}{LongRows}";
        string a = C('A'), t = C('B'), x = C('C'), n = C('D'), e = C('E'), table = C('A', 'E');
        b.S.SetText(0, 20, "a"); b.S.SetText(0, 21, "c"); b.S.SetNumber(1, 20, 3);
        string[] formulas =
        [
            $"COUNTIF({a},3)", $"COUNTIF({t},\"x\")", $"COUNTIF({t},\"<>x\")", $"COUNTIF({t},\"x*\")", $"COUNTIF({x},\">100\")", $"COUNTIF({table},3)", $"COUNTIF({C('A', 'B')},\"x\")", $"COUNTIF({C('B', 'C')},\">=0\")",
            $"SUMIF({a},3,{x})", $"SUMIF({t},\"x\",{x})", $"SUMIF({t},\"<>x\",{x})", $"SUMIF({x},\">100\")", $"SUMIF({C('A', 'B')},3,{C('C', 'D')})", $"SUMIF({C('A', 'E')},3)", $"AVERAGEIF({a},3,{x})", $"AVERAGEIF({t},\"y\",{C('E')})",
            $"COUNTIFS({a},3,{t},\"x\")", $"COUNTIFS({t},\"x\",{x},\">100\")", $"COUNTIFS({x},\">100\",{e},\"<3\")", $"SUMIFS({x},{a},3,{t},\"x\")", $"SUMIFS({x},{x},\">50\",{e},2)", $"AVERAGEIFS({x},{a},3)", $"MAXIFS({x},{a},3,{e},1)", $"MINIFS({x},{t},\"y\")",
            $"MATCH(3,{a},0)", $"MATCH(200,{n},1)", $"MATCH(\"y\",{t},0)", $"MATCH(\"y*\",{t},0)", $"XMATCH(3,{a},0,-1)", $"XMATCH(200.5,{n},-1)", $"XLOOKUP(200,{n},{x})", $"XLOOKUP(3,{a},{t})", $"VLOOKUP(3,{table},3,FALSE)", $"VLOOKUP(200.5,{C('D', 'E')},2)",
            $"LOOKUP(200.5,{n},{x})", $"INDEX({x},MATCH(200,{n},0))", $"INDEX({x},7)", $"SUM(INDEX({table},0,3))", $"RANK(3,{a})", $"RANK.AVG(3,{a},1)", $"PERCENTRANK({x},100)", $"PERCENTRANK.EXC({x},100)",
            $"LARGE({x},3)", $"SMALL({x},3)", $"MEDIAN({x})", $"PERCENTILE({x},0.3)", $"QUARTILE.EXC({x},1)", $"TRIMMEAN({x},0.2)", $"MODE({a})", $"SUM(MODE.MULT({a}))", $"SUM(FREQUENCY({x},{{50,100}}))", $"INDEX(FREQUENCY({x},{{50,100}}),2)",
            $"SUM({x})", $"SUM({table})", $"AVERAGE({x})", $"AVERAGEA({t})", $"COUNT({table})", $"COUNTA({table})", $"COUNTBLANK({table})", $"MAX({x})", $"MIN({x},{a})", $"MAXA({table})", $"PRODUCT({e})", $"STDEV({x})", $"VAR.P({x})", $"DEVSQ({x})", $"AVEDEV({x})", $"SKEW({x})", $"KURT({x})",
            $"GEOMEAN({e})", $"HARMEAN({e})", $"SUMSQ({x})", $"SUMPRODUCT({a},{x})", $"SUMPRODUCT(({a}=3)*{x})", $"SUMPRODUCT(--({t}=\"x\"))", $"SUMXMY2({a},{x})", $"SUMX2PY2({a},{x})", $"CORREL({a},{x})", $"SLOPE({x},{n})", $"INTERCEPT({x},{n})", $"RSQ({x},{n})", $"COVARIANCE.S({a},{x})",
            $"STEYX({x},{n})", $"FORECAST({500},{x},{n})", $"INDEX(LINEST({x},{n}),1)", $"T.TEST({a},{e},2,2)", $"T.TEST({a},{e},2,1)", $"F.TEST({a},{e})", $"Z.TEST({x},100)", $"SUBTOTAL(9,{x})", $"SUBTOTAL(103,{table})", $"AGGREGATE(14,6,{x},2)", $"AGGREGATE(1,5,{x})",
            $"DSUM({C('C', 'E')},3,W1:W2)", $"ROWS(UNIQUE({t}))", $"ROWS(UNIQUE({a},,TRUE))", $"SUM(FILTER({x},{a}=3))", $"INDEX(SORT({x}),5)", $"INDEX(SORTBY({x},{a}),5)", $"SUM(TAKE({x},5))", $"SUM(DROP({x},5))", $"SUM(TAKE({x},-3))", $"SUM(CHOOSECOLS({table},3))",
            $"SUM(CHOOSEROWS({table},7))", $"LEN(TEXTJOIN(\",\",TRUE,{t}))", $"LEN(CONCAT({t}))", $"MMULT(TRANSPOSE({a}),{x})", $"GCD({e})", $"LCM({e})", $"NPV(0.1,{a})", $"IRR({n})", $"AND({n})", $"OR({a})", $"XOR({a})", $"SUM(({a}>3)*({x}<50))", $"MAX(IF({a}=3,{x}))", $"SUM(LARGE({x},{{1,2,3}}))",
            $"SUM(1/COUNTIF({t},{t}))", $"SUM(HSTACK({a},{x}))", $"SUM(VSTACK({a},{x}))", $"SUM(BYROW({C('C', 'D')},LAMBDA(r,MAX(r))))", $"REDUCE(0,{a},LAMBDA(p,q,p+q))", $"PROB({n},{n},1,3)", $"COUNT(1/({a}=3))", $"PEARSON({a},{n})", $"STDEVA({x})", $"VARPA({x})", $"SERIESSUM(0.1,0,1,{a})",
        ];
        for (int i = 0; i < formulas.Length; i++)
        {
            b.S.SetFormula(i, 30, "=" + formulas[i], FormulaKind.Dynamic);
            b.S.SetFormula(i, 32, "=" + formulas[i], FormulaKind.Dynamic);
            b.S.SetFormula(i, 34, "=" + formulas[i], FormulaKind.Fixed, 1, 1);
        }
        b.Calc();
        int worked = formulas.Where((_, i) => b.S.IsUsable(i, 30)).Count();
        T.True(worked > formulas.Length - 12, $"nearly all have a result for use: {worked} of {formulas.Length}: " + string.Join("; ", formulas.Where((_, i) => !b.S.IsUsable(i, 30))));

        Value[] others = [Value.Num(3), Value.Num(1e6), Value.Num(-7.5), Value.Str("x"), Value.Str("y"), Value.Str("1,234"), Value.Bool(false), Value.Err(ErrorCode.NA)];
        var turns = new Turns(formulas.Length * 3);
        for (int col = 0; col < 5; col++)
            foreach (int row in (int[])[0, 1, 199, 255, 256, LongRows - 1])
            {
                Value was = b.S.GetValue(row, col);
                b.S.SetValue(0, 25, was);
                b.S.SetFormula(row, col, "=IF(BESSELJ(1,0)>0,$Z$1,0)");
                turns.Begin(was);
                foreach (var other in (Value[])[was, .. others])
                {
                    b.S.SetValue(0, 25, other);
                    b.Calc();
                    for (int i = 0; i < formulas.Length * 3; i++)
                    {
                        int at = 30 + 2 * (i % 3);
                        string? fault = turns.Look(i, other, b.S.GetValue(i / 3, at), b.S.IsUsable(i / 3, at));
                        T.True(fault == null, $"={formulas[i / 3]} ({i % 3 + 1}) {fault}, with {Name(col)}{row + 1} for viewing only");
                    }
                }
                b.S.SetValue(row, col, was);
            }
        T.Note($"{formulas.Length} formulas over {LongRows} rows, 30 cells for viewing only in turn: {turns.ForUse} results stayed for use.");
    }

    /// <summary>
    /// COUNTIF and SUMIF over a long column, by its index and what is known of the column as a whole, beside the same over
    /// ten cells at a time, which are looked at one by one: the numbers, whether they are for use, and whether a
    /// region's rules leave them open.
    /// </summary>
    static void Parts()
    {
        const int n = 600, part = 10;
        object?[] held =
        [
            1.0, 2.0, 12.0, 1234.0, 1.234, 0.0, -5.0, 43831.0, 43861.0, 45292.0, 0.5, true, false, null, "", "x", "X", "xy", "x\u00ady", "a\u00a0b", "a b", "\u00b5", "\u03bc", "x2", "x\u00b2", "12", "012", "1,234", "1.234", "1234", "(5)", "-5", "5-", "50%",
            "1/2", "0.5", ",5", "31/1/2020", "1/31/2020", "2020-01-31", "31 Jan 2020", "January 2020", "12:30", "0.520833333333333", "TRUE", "$5", "5", "1E3", "1000", "~", "a*", "co-op", "coop", "M\u00fcller", "MU\u0308LLER", "<5", "=x", "e5", "5e",
        ];
        List<object?[]> kinds =
        [
            held, held.Where(o => o is string or null).ToArray(), held.Where(o => o is double or null).ToArray(), ["x", "y", "12", 12.0, null], ["1234", "x"], [43861.0, 5.0, 1234.0],
        ];
        var tests = new List<string>();
        foreach (object? o in held)
        {
            string text = o switch { null => "", double d => d.ToString("R", CultureInfo.InvariantCulture), bool l => l ? "TRUE" : "FALSE", _ => (string)o };
            foreach (string op in (string[])["", "=", "<>", ">", "<", ">=", "<="]) tests.Add(op + text);
        }
        tests.AddRange(["x*", "?", "*b", "~~", "1*", "*,*", "<>x*"]);
        int compared = 0, open = 0, viewing = 0;
        for (int which = 0; which < kinds.Count; which++)
        {
            var any = new Random(which);
            var b = new Book();
            for (int r = 0; r < n; r++)
            {
                object? o = kinds[which][any.Next(kinds[which].Length)];
                if (o is double d) b.S.SetNumber(r, 0, d); else if (o is bool l) b.S.SetBoolean(r, 0, l); else if (o is string s) b.S.SetText(r, 0, s);
                b.S.SetNumber(r, 1, r + 1);
            }
            for (int i = 0; i < tests.Count; i++)
            {
                b.S.SetText(i, 3, tests[i]);
                b.S.SetFormula(i, 4, $"=COUNTIF(A$1:A${n},D{i + 1})");
                b.S.SetFormula(i, 5, $"=SUMIF(A$1:A${n},D{i + 1},B$1:B${n})");
                b.S.SetFormula(i, 6, $"=COUNTIFS(A$1:A${n},D{i + 1},B$1:B${n},\">0\")");
                for (int k = 0; k < n / part; k++)
                {
                    b.S.SetFormula(i, 10 + k, $"=COUNTIF(A${k * part + 1}:A${(k + 1) * part},$D{i + 1})");
                    b.S.SetFormula(i, 10 + n / part + k, $"=SUMIF(A${k * part + 1}:A${(k + 1) * part},$D{i + 1},B${k * part + 1}:B${(k + 1) * part})");
                }
            }
            b.Calc();
            for (int i = 0; i < tests.Count; i++)
                for (int f = 0; f < 3; f++)
                {
                    double sum = 0;
                    bool unsupported = false, all = true;
                    int from = 10 + (f == 1 ? n / part : 0);
                    for (int k = 0; k < n / part; k++)
                    {
                        Value v = b.S.GetValue(i, from + k);
                        if (v.Error == ErrorCode.Unsupported) unsupported = true; else sum += v.Number;
                        all &= b.S.IsUsable(i, from + k);
                    }
                    Value whole = b.S.GetValue(i, 4 + f);
                    bool forUse = b.S.IsUsable(i, 4 + f);
                    compared++;
                    if (unsupported) open++; else if (!all) viewing++;
                    T.True(unsupported ? whole.Error == ErrorCode.Unsupported : whole.IsNumber && whole.Number == sum && forUse == all,
                        $"column {which}, {(f == 0 ? "COUNTIF" : f == 1 ? "SUMIF" : "COUNTIFS")} with {JsonText(tests[i])}: {Book.Show(whole)}{(forUse ? "" : " (not for use)")}, by its parts {(unsupported ? "not calculated" : sum.ToString("R", CultureInfo.InvariantCulture) + (all ? "" : " (not for use)"))}");
                }
        }
        T.Note($"{compared} counts and totals over {n} rows beside their parts: {open} left open by a region's rules, {viewing} for viewing only.");
        T.True(open > 200 && viewing > 20 && compared - open - viewing > 1000, "each kind of answer was met");
    }

    /// <summary>
    /// Neither a result nor its standing hangs on how far a worksheet has been used: a cell far below that nobody reads, there now or cleared
    /// again, changes nothing. x, y and z are ranges of the same rows on one worksheet or on two, which hold numbers, blanks, texts and results for
    /// viewing only down to rows of their own. (A walk of the page found SUMIFS for use or not by the used part of the worksheet with the amounts.)
    /// </summary>
    static void UsedPart()
    {
        string[] formulas =
        [
            "SUM(x)", "SUM(x,y)", "AVERAGE(x)", "AVERAGEA(x)", "COUNT(x)", "COUNTA(x)", "COUNTBLANK(x)", "MIN(x)", "MAXA(x)", "MEDIAN(x)", "PRODUCT(x)", "STDEV.S(x)", "VARPA(x)", "GEOMEAN(x)", "SKEW(x)", "TRIMMEAN(x,0.4)", "LARGE(x,2)",
            "PERCENTILE.INC(x,0.3)", "PERCENTRANK.INC(x,2)", "RANK.EQ(2,x)", "MODE.SNGL(x)", "SUMSQ(x)", "DEVSQ(x)", "Z.TEST(x,2)", "NPV(0.1,x)", "IRR(x)", "MIRR(x,0.1,0.2)", "SERIESSUM(0.5,1,1,x)", "SUBTOTAL(9,x)", "SUBTOTAL(103,x)",
            "AGGREGATE(9,6,x)", "AGGREGATE(14,6,x,1)", "AND(x)", "OR(x)", "XOR(x)", "CONCAT(x)", "TEXTJOIN(\",\",FALSE,x)", "TEXTJOIN(\",\",TRUE,x,y)", "ROWS(x)", "SUM(ROW(x))",
            "COUNTIF(x,\">1\")", "COUNTIF(x,\"\")", "COUNTIF(x,\"<>x\")", "SUMIF(x,\">1\")", "SUMIF(x,\">1\",y)", "SUMIF(x,\"<>x\",y)", "SUMIF(x,\"\",y)", "AVERAGEIF(x,\">1\",y)", "AVERAGEIF(x,\"<>x\",y)",
            "COUNTIFS(x,\">1\",y,\">1\")", "COUNTIFS(x,\"<>x\",y,\"<3\")", "COUNTIFS(x,\"\",y,\"\")", "COUNTIFS(x,\">1\",y,\"<>x\",z,\"<4\")", "SUMIFS(y,x,\">1\")", "SUMIFS(y,x,\"<>x\")", "SUMIFS(y,x,\"\")", "SUMIFS(y,x,\">1\",z,\"<4\")",
            "SUMIFS(y,x,\"<>x\",z,\"<>x\")", "AVERAGEIFS(y,x,\">1\")", "AVERAGEIFS(y,x,\"<>x\",z,\">1\")", "MAXIFS(y,x,\">1\")", "MINIFS(y,x,\"<>x\")", "MAXIFS(y,x,\"\",z,\">0\")",
            "SUMPRODUCT(x)", "SUMPRODUCT(x,y)", "SUMPRODUCT(x,y,z)", "SUMPRODUCT((x>1)*(y>1))", "SUMPRODUCT(--(x<>\"x\"),y)", "SUM(IF(x>1,y,0))", "SUM(IF(x=\"\",1,0))", "SUMX2MY2(x,y)", "SUMXMY2(x,y)",
            "CORREL(x,y)", "COVARIANCE.S(x,y)", "SLOPE(y,x)", "INTERCEPT(y,x)", "RSQ(y,x)", "STEYX(y,x)", "FORECAST.LINEAR(2,y,x)", "T.TEST(x,y,2,1)", "T.TEST(x,y,2,2)", "F.TEST(x,y)", "CHISQ.TEST(x,y)", "PROB(x,y,1,2)", "XNPV(0.1,x,y)", "XIRR(x,y)",
            "SUM(LINEST(y,x))", "SUM(TREND(y,x))", "SUM(LOGEST(y,x))", "SUM(FREQUENCY(x,y))", "SUM(MMULT(TRANSPOSE(x),y))", "SUM(TRANSPOSE(x))",
            "MATCH(2,x,0)", "MATCH(\"x\",x,0)", "XMATCH(2,x)", "XMATCH(2,x,-1)", "MATCH(2,x,1)", "INDEX(y,MATCH(2,x,0))", "INDEX(y,3)", "XLOOKUP(2,x,y,\"none\")", "XLOOKUP(2,x,y,\"none\",-1)", "XLOOKUP(\"x\",x,y,\"none\",0,-1)", "LOOKUP(2,x,y)", "LOOKUP(2,x)",
            "SUM(FILTER(y,x>1,0))", "COUNT(FILTER(x,y<>\"x\",0))", "SUM(SORT(x))", "SUM(SORTBY(y,x))", "COUNTA(UNIQUE(x))", "SUM(TAKE(x,3))", "SUM(TAKE(x,-3))", "SUM(DROP(x,2))", "SUM(TOCOL(x,1))", "COUNTA(TOCOL(x))", "SUM(VSTACK(x,y))", "COUNTA(HSTACK(x,y))",
            "ROWS(TRIMRANGE(x))", "SUM(CHOOSEROWS(x,2,3))", "SUM(OFFSET(x,1,0))", "SUM(EXPAND(x,9,1,0))", "SUM(WRAPROWS(x,2,0))", "SUM(BYROW(x,LAMBDA(r,SUM(r))))", "SUM(MAP(x,y,LAMBDA(a,b,IF(a>1,b,0))))", "REDUCE(0,x,LAMBDA(a,b,a+N(b)))",
            "DSUM(w,1,w)", "DCOUNT(w,1,w)", "VLOOKUP(2,w,2,FALSE)", "SUM(w)", "SUMIFS(y,x,\">=\"&z)", "SUM(SUMIF(x,z,y))", "SUM(COUNTIF(x,y))",
        ];
        int asked = 0, viewing = 0, errors = 0;
        int rounds = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_MORE"), out int more) ? 6 * more : 6, skip = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_SKIP"), out int from) ? from : 0;
        var wrong = new SortedDictionary<string, string>(StringComparer.Ordinal);
        for (int seed = skip + 1; seed <= skip + rounds; seed++)
        {
            var any = new Random(seed);
            const int n = 7;
            // Column A and B of two worksheets, each with contents down to a row of its own.
            var cells = new List<(int Sheet, int Row, int Col, object Held, bool Viewing)>();
            for (int s = 0; s < 2; s++)
            {
                int most = any.Next(1, n + 1);
                for (int c = 0; c < 2; c++)
                    for (int r = 0; r < most; r++)
                        if (any.Next(5) != 0) cells.Add((s, r, c, any.Next(8) switch { 0 => "x", 1 => true, 2 => "", _ => (double)any.Next(0, 5) }, any.Next(5) == 0));
            }
            bool wholeColumns = any.Next(4) == 0;
            string[] ranges = [.. new[] { "Data!A", "Data!B", "Other!A", "Other!B" }.Select(at => wholeColumns ? at + ":" + at[^1] : $"{at}1:{at[^1]}{n}")];
            var asks = new List<string>();
            foreach (string formula in formulas)
            {
                int x = any.Next(4), y = any.Next(4), z = any.Next(4);
                string wide = any.Next(2) == 0 ? "Data" : "Other", text = formula;
                foreach (var (sign, range) in ((char, string)[])[('x', ranges[x]), ('y', ranges[y]), ('z', ranges[z]), ('w', wholeColumns ? wide + "!A:B" : $"{wide}!A1:B{n}")])
                    text = System.Text.RegularExpressions.Regex.Replace(text, $@"(?<![A-Za-z""]){sign}(?![A-Za-z""(])", range);
                // A whole column is more than an array of these can hold.
                if (wholeColumns && System.Text.RegularExpressions.Regex.IsMatch(formula, "ROW\\(|MMULT|TRANSPOSE|EXPAND|OFFSET|TEXTJOIN|CONCAT|WRAPROWS|STACK|BYROW|MAP|REDUCE|TOCOL|SUMIF\\(x,z|COUNTIF\\(x,y|z\\)$|[xy][<>=]|SORT|UNIQUE|LINEST|TREND|LOGEST|FREQUENCY")) continue;
                asks.Add("=" + text);
            }
            Workbook Made(int variant)
            {
                var book = new Book();
                book.W.RenameSheet(book.S, "Data");
                Sheet[] sheets = [book.S, book.W.AddSheet("Other")];
                var results = book.W.AddSheet("Results");
                foreach (var (s, r, c, held, unsure) in cells)
                {
                    if (unsure) sheets[s].SetFormula(r, c, held switch { string text => $"=IF(BESSELJ(1,0)>0,\"{text}\",0)", bool => "=IF(BESSELJ(1,0)>0,TRUE,0)", _ => string.Create(CultureInfo.InvariantCulture, $"=IF(BESSELJ(1,0)>0,{held},0)") });
                    else if (held is string text) sheets[s].SetText(r, c, text);
                    else if (held is bool logical) sheets[s].SetBoolean(r, c, logical);
                    else sheets[s].SetNumber(r, c, (double)held);
                }
                for (int s = 0; s < 2; s++) if ((variant & 1 << s) != 0) sheets[s].SetNumber(400, 9, 1);
                for (int i = 0; i < asks.Count; i++) results.SetFormula(i, 0, asks[i]);
                book.Calc();
                // The far cell goes, and the worksheet has been used as far as before: everything is worked out again.
                if ((variant & 4) != 0)
                {
                    for (int s = 0; s < 2; s++) sheets[s].Clear(400, 9);
                    for (int i = 0; i < asks.Count; i++) results.SetFormula(i, 0, asks[i]);
                    book.Calc();
                }
                return book.W;
            }
            var plain = Made(0).FindSheet("Results")!;
            foreach (int variant in (int[])[1, 2, 3, 7])
            {
                var other = Made(variant).FindSheet("Results")!;
                for (int i = 0; i < asks.Count; i++)
                {
                    asked++;
                    Value a = plain.GetValue(i, 0), b = other.GetValue(i, 0);
                    bool forUse = plain.IsUsable(i, 0), stillForUse = other.IsUsable(i, 0);
                    if (a.IsError) errors++; else if (!forUse) viewing++;
                    if (Book.Show(a) == Book.Show(b) && forUse == stillForUse) continue;
                    wrong.TryAdd(System.Text.RegularExpressions.Regex.Match(asks[i], @"^=[A-Z0-9.(]+").Value + (wholeColumns ? " whole columns" : ""), $"seed {seed}, {asks[i]}: {Book.Show(a)}{(forUse ? "" : " ≈")}, with a far cell in use ({variant}) {Book.Show(b)}{(stillForUse ? "" : " ≈")}");
                }
            }
        }
        T.Note($"{asked} answers beside those with another used part, {errors} of them errors and {viewing} for viewing only.");
        T.True(wrong.Count == 0, $"{wrong.Count} kinds: " + string.Join("; ", wrong.Values.Take(40)));
        T.True(viewing > asked / 20 && asked - errors - viewing > asked / 20, "both standings were met");
    }

    static string JsonText(string s) => System.Text.Json.JsonSerializer.Serialize(s);

    /// <summary>COUNTIFS and its kin with tests on worksheets whose used parts end at different rows, and ranges that start at different rows, beside a loop over the rows.</summary>
    static void DifferentLengths()
    {
        int asked = 0;
        for (int seed = 1; seed <= 12; seed++)
        {
            var any = new Random(seed);
            var b = new Book();
            int[] used = [12, 130, 500];
            var sheets = new[] { b.S, b.W.AddSheet("Middle"), b.W.AddSheet("Long") };
            string[] names = ["Sheet1", "Middle", "Long"];
            var cells = new object?[3, 2, 700];
            for (int s = 0; s < 3; s++)
                for (int r = 0; r < used[any.Next(4) == 0 ? any.Next(3) : s]; r++)
                {
                    cells[s, 0, r] = any.Next(5) switch { 0 => null, 1 => "", 2 => "y", _ => "x" };
                    cells[s, 1, r] = any.Next(6) switch { 0 => null, 1 => "text", _ => (double)any.Next(9) };
                    for (int c = 0; c < 2; c++)
                        if (cells[s, c, r] is string text) sheets[s].SetText(r, c, text); else if (cells[s, c, r] is double d) sheets[s].SetNumber(r, c, d);
                }
            var results = b.W.AddSheet("Results");
            var expected = new List<(double Count, double Sum, double Most, int Numbers)>();
            for (int i = 0; i < 160; i++)
            {
                int rows = any.Next(3) switch { 0 => 40, 1 => 200, _ => 600 }, tests = 1 + any.Next(3);
                bool whole = any.Next(4) == 0;
                (int Sheet, int Col, int From, string Test)[] made = Enumerable.Range(0, tests + 1).Select(_ => (any.Next(3), any.Next(2), whole ? 0 : any.Next(30), "")).ToArray();
                for (int t = 0; t < tests; t++)
                    made[t].Test = made[t].Col == 0 ? (any.Next(6) switch { 0 => "x", 1 => "<>x", 2 => "", 3 => "=", 4 => "<>", _ => "y" }) : (any.Next(5) switch { 0 => ">4", 1 => "<>3", 2 => "3", 3 => "", _ => "<=5" });
                made[tests].Col = 1;
                string Range((int Sheet, int Col, int From, string Test) m) => whole ? $"{names[m.Sheet]}!{Name(m.Col)}:{Name(m.Col)}" : $"{names[m.Sheet]}!{Name(m.Col)}{m.From + 1}:{Name(m.Col)}{m.From + rows}";
                string pairs = string.Join(',', made.Take(tests).Select(m => $"{Range(m)},\"{m.Test}\""));
                results.SetFormula(i, 0, $"=COUNTIFS({pairs})");
                results.SetFormula(i, 1, $"=SUMIFS({Range(made[tests])},{pairs})");
                results.SetFormula(i, 2, $"=MAXIFS({Range(made[tests])},{pairs})");
                results.SetFormula(i, 3, $"=IFERROR(AVERAGEIFS({Range(made[tests])},{pairs}),-1)");
                double count = 0, sum = 0, most = double.NegativeInfinity;
                int numbers = 0, depth = whole ? 700 : rows;
                bool Passes((int Sheet, int Col, int From, string Test) m, int r)
                {
                    object? o = m.From + r < 700 ? cells[m.Sheet, m.Col, m.From + r] : null;
                    return m.Test switch
                    {
                        "x" or "y" => o is string s && s == m.Test, "<>x" => !(o is string s && s == "x"), "" => o is null or "", "=" => o is null, "<>" => o is not null,
                        ">4" => o is double d && d > 4, "<>3" => !(o is double d && d == 3), "3" => o is double d && d == 3, _ => o is double d && d <= 5,
                    };
                }
                for (int r = 0; r < depth; r++)
                {
                    if (!made.Take(tests).All(m => Passes(m, r))) continue;
                    count++;
                    if (made[tests].From + r < 700 && cells[made[tests].Sheet, 1, made[tests].From + r] is double d) { sum += d; most = Math.Max(most, d); numbers++; }
                }
                if (whole && made.Take(tests).All(m => Passes(m, 700))) count += 1_048_576 - 700;
                expected.Add((count, sum, numbers == 0 ? 0 : most, numbers));
            }
            b.Calc();
            for (int i = 0; i < expected.Count; i++)
            {
                asked++;
                var (count, sum, most, numbers) = expected[i];
                double[] want = [count, sum, most, numbers == 0 ? -1 : sum / numbers];
                for (int f = 0; f < 4; f++)
                {
                    Value v = results.GetValue(i, f);
                    T.True(v.IsNumber && Math.Abs(v.Number - want[f]) <= 1e-12 * Math.Abs(want[f]) && results.IsUsable(i, f), $"seed {seed}: {results.GetFormula(i, f)}: {Book.Show(v)}, by the rows {want[f]:R}");
                }
            }
        }
        T.Note($"{4 * asked} formulas with tests on three worksheets of different length.");
    }

    /// <summary>
    /// Totals over windows of up to 900 rows, filled down: their edges move with the formula or stay, above it and below. After
    /// every change of a few cells each total must be that of the numbers as they are now.
    /// </summary>
    static void Windows()
    {
        const int n = 2100;
        for (int seed = 1; seed <= 3; seed++)
        {
            var any = new Random(seed);
            var b = new Book();
            var held = new double[n];
            for (int r = 0; r < n; r++) b.S.SetNumber(r, 0, held[r] = any.Next(1000));
            var filled = new List<(int Row, int Col, int Rows, int Top, bool TopMoves, int Bottom, bool BottomMoves)>();
            for (int col = 2; col < 26; col++)
            {
                int rows = any.Next(3) switch { 0 => 3, 1 => 90, _ => 700 }, row = any.Next(n - rows);
                bool topMoves = any.Next(3) != 0, bottomMoves = any.Next(3) != 0;
                // Edges as distances from the formula's row where they move with it, as rows where they stay.
                int top = topMoves ? any.Next(-row, n - row - rows + 1) : any.Next(n), bottom = bottomMoves ? Math.Clamp((topMoves ? top : top - row) + any.Next(-900, 900), -row, n - row - rows) : any.Next(n);
                filled.Add((row, col, rows, top, topMoves, bottom, bottomMoves));
                for (int r = row; r < row + rows; r++)
                    b.S.SetFormula(r, col, $"=SUM({(topMoves ? "A" + (r + top + 1) : "A$" + (top + 1))}:{(bottomMoves ? "A" + (r + bottom + 1) : "A$" + (bottom + 1))})");
            }
            for (int step = 0; step < 25; step++)
            {
                b.Calc();
                foreach (var (row, col, rows, top, topMoves, bottom, bottomMoves) in filled)
                    for (int r = row; r < row + rows; r += step % 5 == 0 ? 1 : 1 + any.Next(9))
                    {
                        int from = topMoves ? r + top : top, to = bottomMoves ? r + bottom : bottom;
                        double sum = 0;
                        for (int k = Math.Min(from, to); k <= Math.Max(from, to); k++) sum += held[k];
                        Value v = b.S.GetValue(r, col);
                        T.True(v.IsNumber && v.Number == sum && b.S.IsUsable(r, col), $"seed {seed}, step {step}: {b.S.GetFormula(r, col)}: {Book.Show(v)}, the numbers make {sum}");
                    }
                for (int k = 0; k < 1 + any.Next(3); k++) { int r = any.Next(n); b.S.SetNumber(r, 0, held[r] = any.Next(1000)); }
            }
        }
    }

    static void HiddenAndUnsure()
    {
        var b = new Book();
        for (int r = 0; r < 10; r++) b.S.SetNumber(r, 0, r + 1);
        b.F("A4", "=4*(BESSELJ(1,0)>0)");
        string[] formulas = ["=SUBTOTAL(9,A1:A10)", "=SUBTOTAL(109,A1:A10)", "=AGGREGATE(9,4,A1:A10)", "=AGGREGATE(9,5,A1:A10)", "=AGGREGATE(14,5,A1:A10,7)", "=AGGREGATE(14,4,A1:A10,1)", "=SUBTOTAL(103,A1:A10)", "=SUBTOTAL(2,A5:A10)"];
        for (int i = 0; i < formulas.Length; i++) b.S.SetFormula(i, 2, formulas[i]);
        void Look(string what, double[] answers, string forUse)
        {
            b.Calc();
            for (int i = 0; i < formulas.Length; i++)
            {
                Value v = b.S.GetValue(i, 2);
                T.True(v.IsNumber && v.Number == answers[i] && b.S.IsUsable(i, 2) == (forUse[i] == 'x'), $"{what}: {formulas[i]}: {Book.Show(v)}{(b.S.IsUsable(i, 2) ? "" : " (not for use)")}");
            }
        }
        Look("no row hidden", [55, 55, 55, 55, 4, 10, 10, 6], ".......x");
        b.S.SetHiddenRows([(2, 4)], filtered: false);
        Look("three rows hidden by hand", [55, 43, 55, 43, 1, 10, 7, 6], ".x.xx.xx");
        b.S.SetHiddenRows([(2, 4)], filtered: true);
        Look("three rows filtered out", [43, 43, 55, 43, 1, 10, 7, 5], "xx.xx.xx");
        b.S.SetHiddenRows([(4, 6)], filtered: true);
        Look("three other rows filtered out", [37, 37, 55, 37, 1, 10, 7, 3], ".......x");
        b.S.SetHiddenRows([], filtered: false);
        Look("shown again", [55, 55, 55, 55, 4, 10, 10, 6], ".......x");
    }

    static void Neighbours()
    {
        // An old array formula that this engine does not read: its own cells are not for use, the cells round it are.
        var b = new Book();
        b.S.SetFormula(1, 1, "=TABLE(A1,A2)", FormulaKind.NotRead, 2, 3);
        T.Same(b.S.GetFormulaKind(1, 1), FormulaKind.NotRead, "not read");
        for (int r = 0; r < 5; r++)
            for (int c = 0; c < 6; c++)
            {
                bool inside = r is 1 or 2 && c is >= 1 and <= 3;
                if (!inside) b.S.SetNumber(r, c, 10 * r + c);
                b.S.SetFormula(10 + r, c, $"={Name(c)}{r + 1}");
            }
        b.Calc();
        for (int r = 0; r < 5; r++)
            for (int c = 0; c < 6; c++)
            {
                bool inside = r is 1 or 2 && c is >= 1 and <= 3;
                T.True(b.S.IsUsable(10 + r, c) == !inside && (inside || b.S.GetValue(10 + r, c).Number == 10 * r + c), $"what reads {Name(c)}{r + 1} {(inside ? "is not for use" : "is for use")}");
            }

        // A formula without a result might fill cells beside it; one that gives a single value whatever its result cannot.
        foreach (var (formula, single) in ((string, bool)[])
        [
            ("INDEX(A1:A5,1)", true), ("INDEX(A1:E1,1)", true), ("INDEX(A1:E1,1,1)", true), ("INDEX(A1:B5,1,1)", true), ("INDEX(A1:B5,1)", false), ("INDEX(A1:A5,0)", false), ("INDEX(A1:A5,{1;2})", false),
            ("XLOOKUP(A1,A1:E1,A2:E2)", true), ("XLOOKUP(A1,A1:A5,B1:B5)", true), ("XLOOKUP(A1,A1:A5,B1:C5)", false), ("XLOOKUP(A1,A1:E1,A2:E3)", false), ("XLOOKUP(A1,A1:A1,B1:B1)", true), ("XLOOKUP(A1,A1:A1,B1:C1)", false), ("XLOOKUP(A1,A1:A1,B1:B2)", false),
            ("VLOOKUP(A1,A1:B5,2,FALSE)", true), ("MATCH(A1,A1:A5,0)", true), ("MATCH(A1:A2,A1:A5,0)", false), ("A1+1", true), ("A1:A5+1", false), ("SUM(A1:A5)", true), ("SORT(A1:A5)", false),
        ])
        {
            var one = new Book();
            for (int r = 1; r < 5; r++) for (int c = 0; c < 5; c++) one.S.SetNumber(r, c, 5 * r + c);
            one.F("A1", "=NOSUCHFUNCTION(1)");
            one.S.SetFormula(0, 9, "=" + formula, FormulaKind.Dynamic);
            one.F("T1", "=COUNT(K1:N1,J2:N6)");
            one.Calc();
            T.True(one.V("J1").Error == ErrorCode.Unsupported, $"={formula} has no result: {Book.Show(one.V("J1"))}");
            T.True(one.Usable("T1") == single, $"beside ={formula}, which {(single ? "is one value" : "might fill more cells")}, a count of the empty cells is {(one.Usable("T1") ? "" : "not ")}for use");
            // With a formula in its place that has a result, the cells round it are certain again.
            one.F("J1", "=1+1").Calc();
            T.True(one.Usable("T1") && one.V("T1").Number == 0, $"={formula} taken away again: the count is for use");
        }

        // References that would begin or end off the worksheet, a database that begins below the first row, names that need quotation marks.
        b = new Book();
        for (int r = 0; r < 12; r++) { b.S.SetNumber(r, 0, r); b.S.SetNumber(r, 1, r % 3); }
        b.Set("A5", "Age").Set("B5", "Group").Set("D1", "Group").Set("D2", ">0").Set("E1", "Age").Set("E2", ">=6");
        foreach (string off in new[] { "OFFSET(B2:C3,-2,0)", "SUM(OFFSET(A1:A3,-1,0))", "SUM(OFFSET(A2:B3,0,-1))", "SUM(OFFSET(A1048575:A1048576,1,0))", "SUM(OFFSET(XFC1:XFD1,0,1))", "SUM(OFFSET(B1,0,0,1,16384))", "SUM(OFFSET(A2,0,0,1048576,1))", "SUM(OFFSET(A3,0,0,-4,1))" })
            b.IsError(off, ErrorCode.Ref);
        b.IsNumber("SUM(OFFSET(A3,0,0,-3,1))", 3);
        b.IsNumber("SUM(OFFSET(A1,0,0,1,16384))", 0);
        b.IsNumber("DCOUNT(A5:B1048576,\"Age\",D1:E2)", 4);
        b.IsNumber("DCOUNT(A5:B12,\"Age\",D1:E2)", 4);
        b.IsError("SUM(MAP({1;2},5,LAMBDA(a,b,a+b)))", ErrorCode.Value);
        b.IsText("ADDRESS(1,1,1,TRUE,\"A1\")", "'A1'!$A$1");
        b.IsText("ADDRESS(1,1,1,TRUE,\"Data\")", "Data!$A$1");
        T.True(b.Eval("ROWS(EXPAND(1,1048576,20))").Error == ErrorCode.Unsupported, "an array of twenty million cells is not made");
    }

    static void EveryDay()
    {
        static bool Might(string text, double x) => RegionText.Read(text) is { } r && r.MightBe(x);
        string[] forms = ["d/M/yyyy", "M/d/yyyy", "dd/MM/yy", "MM/dd/yy", "yyyy-MM-dd", "yyyy/M/d", "d.M.yyyy", "dd.MM.yy", "d-M-yyyy", "d MMM yyyy", "dd-MMM-yy", "d MMMM yyyy", "MMMM d, yyyy", "MMM d, yyyy"];
        int read = 0;
        for (var day = new DateTime(2023, 1, 1); day.Year < 2025; day = day.AddDays(1))
        {
            double serial = (day - new DateTime(1899, 12, 30)).TotalDays;
            foreach (string form in forms)
            {
                string text = day.ToString(form, CultureInfo.InvariantCulture);
                read++;
                T.True(Might(text, serial), $"{text} might be {serial}, the {day:d MMMM yyyy}");
                T.True(!Might(text, serial + 0.5) && !Might(text, serial + 400), $"{text} is neither noon of the {day:d MMMM yyyy} nor a day of 400 days later");
            }
            string time = day.ToString("d/M/yyyy", CultureInfo.InvariantCulture) + " 18:00";
            T.True(Might(time, serial + 0.75) && !Might(time, serial + 400.75), $"{time} might be six in the evening of that day, not of another");
        }
        T.Note($"{read} dates in {forms.Length} forms.");
        foreach (var (text, x) in ((string, double)[])[("1e5", 100000), ("1E5", 100000), ("5e3", 5000), ("2.5e-3", 0.0025), ("(12)", -12), ("( 12 )", -12), ("(1,234)", -1234), ("12%", 0.12), ("(12%)", -0.12)])
            T.True(Might(text, x) || Value.TryParseNumber(text, out double plain) && plain == x, $"{text} might be {x}");
        foreach (string text in new[] { "e5", "e", "5e", "5e+", "(12", "12)", "(", ")", "()", "((12))", "12()", "1,2,3 apples", "32/13/2024", "0/0/2024", "31/31/2024" })
        {
            T.True(!Value.TryParseNumber(text, out _), $"{text} is no number");
            foreach (double x in new[] { 5, 12, -12, 0, 100000, 45292, 45322, 45657 }) T.True(!Might(text, x), $"{text} is {x} nowhere");
        }
    }

    static void FarOut()
    {
        var b = new Book();
        static string D(double x) => x.ToString("R", CultureInfo.InvariantCulture);
        foreach (var (x, df, density) in ((double, int, double)[])
        [
            (0, 1, 0.31830988618379069), (1e-08, 1, 0.31830988618379069), (0.5, 1, 0.2546479089470326), (3, 1, 0.031830988618379061), (40, 1, 0.00019881941672941336),
            (1000, 1, 3.1830956787422288e-07), (1e+06, 1, 3.1830988618347225e-13), (1e+07, 1, 3.1830988618378824e-15), (1e+08, 1, 3.1830988618379037e-17),
            (1e+09, 1, 3.1830988618379114e-19), (3e+10, 1, 3.5367765131532264e-22), (1e+15, 1, 3.1830988618379129e-31), (1e+30, 1, 3.1830988618378933e-61),
            (1e+60, 1, 3.1830988618379022e-121), (0, 2, 0.35355339059327379), (1e-08, 2, 0.35355339059327373), (0.5, 2, 0.29629629629629628),
            (3, 2, 0.027410122234342152), (40, 2, 1.5595748834703731e-05), (1000, 2, 9.9999700000750101e-10), (1e+06, 2, 9.9999999999699716e-19),
            (1e+07, 2, 9.9999999999996737e-22), (1e+08, 2, 9.9999999999999698e-25), (1e+09, 2, 1.0000000000000018e-27), (3e+10, 2, 3.7037037037036937e-32),
            (1e+15, 2, 1.0000000000000099e-45), (1e+30, 2, 1.0000000000000124e-90), (1e+60, 2, 1.0000000000000171e-180), (0, 3, 0.36755259694786135),
            (1e-08, 3, 0.36755259694786135), (0.5, 3, 0.31318091100882867), (3, 3, 0.022972037309241342), (40, 3, 1.2873450289638441e-06),
            (1000, 3, 3.3079535247798373e-12), (1e+06, 3, 3.3079733725108939e-24), (1e+07, 3, 3.3079733725305466e-28), (1e+08, 3, 3.307973372530738e-32),
            (1e+09, 3, 3.3079733725307364e-36), (3e+10, 3, 4.0839177438650781e-42), (1e+15, 3, 3.3079733725307413e-60), (1e+30, 3, 3.3079733725307532e-120),
            (1e+60, 3, 3.3079733725306827e-240), (0, 5, 0.37960668982249446), (1e-08, 5, 0.37960668982249446), (0.5, 5, 0.32791853132274656),
            (3, 5, 0.017292578800222967), (40, 5, 1.1476745739098749e-08), (1000, 5, 4.7450124472385977e-17), (1e+06, 5, 4.7450836227099592e-35),
            (1e+07, 5, 4.7450836227803856e-41), (1e+08, 5, 4.7450836227811378e-47), (1e+09, 5, 4.745083622781163e-53), (3e+10, 5, 6.5090310326216407e-62),
            (1e+15, 5, 4.7450836227812426e-89), (1e+30, 5, 4.7450836227812699e-179), (0, 10, 0.38910838396603109), (1e-08, 10, 0.38910838396603109),
            (0.5, 10, 0.33969513635207776), (3, 10, 0.011400549464542529), (40, 10, 2.8348381606424321e-13), (1000, 10, 1.2304010764181489e-28),
            (1e+06, 10, 1.2304687499323388e-61), (1e+07, 10, 1.2304687499993281e-72), (1e+08, 10, 1.2304687499999971e-83), (1e+09, 10, 1.2304687499999741e-94),
            (3e+10, 10, 6.946032108926178e-111), (1e+15, 10, 1.230468750000015e-160), (0, 30, 0.39563218489409779), (1e-08, 30, 0.39563218489409774),
            (0.5, 30, 0.34787857969720454), (3, 30, 0.0067790627460931003), (40, 30, 5.0554892861732907e-28), (1000, 30, 3.1079149009704956e-71),
            (1e+06, 30, 3.1093603943229541e-164), (1e+07, 30, 3.1093603957541205e-195), (1e+08, 30, 3.1093603957687338e-226), (1e+09, 30, 3.1093603957687431e-257),
            (3e+10, 30, 5.0339878882189278e-303), (0, 200, 0.39844391616993047), (1e-08, 200, 0.39844391616993047), (0.5, 200, 0.35143339354351133),
            (3, 200, 0.0047772724505503218), (40, 200, 5.0002877967911964e-97),
        ])
        {
            b.IsNear($"T.DIST({D(x)},{df},FALSE)", density, 2e-12);
            b.IsNear($"T.DIST(-{D(x)},{df},FALSE)", density, 2e-12);
        }
        b.IsError("CHISQ.INV(-0.1,3)", ErrorCode.Num);
        b.IsError("CHISQ.INV(1,3)", ErrorCode.Num);
        b.IsNumber("CHISQ.INV(0,3)", 0);
        foreach (var (type, tails, p) in ((int, int, double)[])[(1, 1, 0.16141446721709515), (1, 2, 0.32282893443419031), (2, 1, 0.13855130199387544), (2, 2, 0.27710260398775088), (3, 1, 0.18456896486018631), (3, 2, 0.36913792972037263)])
            b.IsNear($"T.TEST({{1.5,2.25}},{{3,7.5}},{tails},{type})", p, 1e-13);
        foreach (var (type, tails, p) in ((int, int, double)[])[(2, 1, 0.21903154685626489), (2, 2, 0.43806309371252977), (3, 1, 0.14407503223201207), (3, 2, 0.28815006446402414)])
            b.IsNear($"T.TEST({{1.5,2.25}},{{4,1,9,2.5}},{tails},{type})", p, 1e-13);
    }
}
