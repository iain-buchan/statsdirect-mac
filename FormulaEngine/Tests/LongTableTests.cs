using System.Globalization;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// Counting, adding and looking up on long tables, where the engine keeps an index of a column, the numbers of a range in
/// order, or an answer given before. The answers must be those it gives by going through the cells one by one, which it
/// does in a table that changes before every formula.
/// </summary>
static class LongTableTests
{
    const int Rows = 300;

    public static void All()
    {
        int more = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_MORE"), out int asked) && asked > 0 ? asked : 1;
        T.RunLong("long tables: kept answers are those of going through the cells", () => { for (int seed = 1; seed <= 6 * more; seed++) Compare(seed); });
        T.Run("long tables: a count and a total on every row", Quickly);
    }

    // What a column of a real table may hold: a few groups, codes, dates kept as text, numbers with noise in their last figures.
    static readonly string[] Texts = ["x", "X", "y", "müller", "MÜLLER", "Mueller", "12", "1E3", "", " ", "a b", "1/2", "1,234", "01/02/2024", "1/2/2024", "3 May", "yes", "no", "TRUE", "~", "a*", "a?c", "abc",
        "mu\u0308ller", "x\u00ADy", "xy", "ａｂｃ", "ß", "ss", "Å", "A\u030A"];

    static Value Cell(Random any, int column, int row) => column switch
    {
        0 => Value.Num(any.Next(12)),
        1 => Value.Num(any.Next(4) switch { 0 => 0.3, 1 => 0.1 + 0.2, 2 => 12, _ => any.Next(2000) / 8.0 }),
        2 => Value.Str(Texts[any.Next(12) == 0 ? Texts.Length - 1 - any.Next(8) : any.Next(5)]),
        3 => any.Next(12) switch { 0 => Value.Empty, 1 => Value.Bool(any.Next(2) == 0), 2 => Value.Err(ErrorCode.NA), 3 or 4 or 5 => Value.Num(any.Next(20)), _ => Value.Str(Texts[any.Next(Texts.Length)]) },
        4 => any.Next(150) == 0 ? Value.Err(ErrorCode.Div0) : any.Next(9) == 0 ? Value.Str("n/a") : Value.Num(any.Next(1000) / 10.0),
        _ => row % 40 == 0 ? Value.Empty : Value.Str(Texts[any.Next(8)]),
    };

    static string Formula(Random any)
    {
        string Column(int c) => ((char)('A' + c)).ToString();
        int row = 1 + any.Next(Rows), depth = any.Next(4) switch { 0 => row, 1 => Rows + 40, _ => Rows }, from = any.Next(4) == 0 ? 1 + any.Next(80) : 1;
        if (depth < from) from = 1;
        string Range(int c) => $"T!{Column(c)}${from}:{Column(c)}${depth}";
        string Test()
        {
            string cell = $"T!{Column(any.Next(6))}{row}";
            return any.Next(12) switch
            {
                0 => $"\">\"&{cell}", 1 => $"\"<=\"&{cell}", 2 => $"\"<>\"&{cell}", 3 => $"{cell}&\"*\"", 4 => $"\"{Texts[any.Next(Texts.Length)].Replace("\"", "")}\"",
                5 => any.Next(20).ToString(CultureInfo.InvariantCulture), 6 => $"\"=\"&{cell}", _ => cell,
            };
        }
        int column = any.Next(6), tests = 1 + any.Next(3);
        string Pairs() => string.Join(',', Enumerable.Range(0, tests).Select(_ => $"{Range(any.Next(6))},{Test()}"));
        return any.Next(14) switch
        {
            0 or 1 => $"COUNTIF({Range(column)},{Test()})",
            2 => $"SUMIF({Range(column)},{Test()},{Range(any.Next(5))})",
            3 => $"SUMIF({Range(column)},{Test()})",
            4 => $"AVERAGEIF({Range(column)},{Test()},T!E{1 + any.Next(9)})",
            5 or 6 => $"COUNTIFS({Pairs()})",
            7 or 8 => $"SUMIFS({Range(any.Next(5))},{Pairs()})",
            9 => $"AVERAGEIFS({Range(4)},{Pairs()})",
            10 => $"{(any.Next(2) == 0 ? "MAXIFS" : "MINIFS")}({Range(1)},{Pairs()})",
            11 => $"MATCH(T!{Column(column)}{row},{Range(column)},0)",
            12 => $"RANK(T!A{row},{Range(0)})",
            _ => $"COUNTIF(T!A${from}:C${depth},{Test()})",
        };
    }

    static void Compare(int seed)
    {
        var any = new Random(seed);
        var kept = new Workbook();
        var plain = new Workbook();
        var cells = new Value[Rows, 6];
        var tables = new[] { kept.AddSheet("T"), plain.AddSheet("T") };
        var answers = new[] { kept.AddSheet("Answers"), plain.AddSheet("Answers") };
        void Put(int row, int column)
        {
            cells[row, column] = Cell(any, column, row);
            foreach (var table in tables) table.SetValue(row, column, cells[row, column]);
        }
        for (int r = 0; r < Rows; r++) for (int c = 0; c < 6; c++) Put(r, c);
        // In every third table one column holds a result for viewing only.
        if (seed % 3 == 0)
        {
            int at = 2 + any.Next(Rows - 2), column = any.Next(5);
            foreach (var table in tables) table.SetFormula(at, column, "=BESSELJ(1,0)");
        }
        var formulas = Enumerable.Range(0, 1200).Select(_ => Formula(any)).ToArray();
        for (int i = 0; i < formulas.Length; i++) answers[0].SetFormula(i, 0, "=" + formulas[i]);
        for (int round = 0; round < 2; round++)
        {
            kept.Recalculate();
            for (int i = 0; i < formulas.Length; i++)
            {
                // The same table, but every column of it has just been written, and nothing kept of it is true any more.
                for (int c = 0; c < 6; c++) { tables[1].SetValue(1, c, Value.Num(-77)); tables[1].SetValue(1, c, cells[1, c]); }
                answers[1].SetFormula(0, 0, "=" + formulas[i]);
                plain.Recalculate();
                Value there = answers[1].GetValue(0, 0), here = answers[0].GetValue(i, 0);
                bool same = there.Kind == here.Kind && (there.IsText ? there.Text == here.Text : there.Number == here.Number) &&
                            answers[0].IsUsable(i, 0) == answers[1].IsUsable(0, 0);
                T.True(same, same ? "" : $"seed {seed}, round {round + 1}, ={formulas[i]}: {Book.Show(here)}{(answers[0].IsUsable(i, 0) ? "" : " (viewing only)")}, " +
                                         $"cell by cell {Book.Show(there)}{(answers[1].IsUsable(0, 0) ? "" : " (viewing only)")}");
            }
            // Some cells change, and every kept answer that read them with them.
            for (int k = 0; k < 25; k++) Put(any.Next(Rows - 3) + 3, any.Next(5));
        }
    }

    /// <summary>50,000 rows, on each a count with two tests, a running count and a total for a group: minutes, one cell after another.</summary>
    static void Quickly()
    {
        const int n = 50_000;
        var b = new Book();
        var count = new Dictionary<int, int>();
        for (int r = 0; r < n; r++)
        {
            b.S.SetNumber(r, 0, r * 7919L % 5003);
            b.S.SetText(r, 1, "g" + r % 3);
            b.S.SetNumber(r, 2, r % 11);
            b.S.SetFormula(r, 3, $"=COUNTIFS(A$1:A${n},A{r + 1},B$1:B${n},B{r + 1})");
            b.S.SetFormula(r, 4, $"=COUNTIF(A$1:A{r + 1},A{r + 1})");
            b.S.SetFormula(r, 5, $"=SUMIFS(C$1:C${n},B$1:B${n},B{r + 1},C$1:C${n},\">\"&C{r + 1})");
        }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        b.Calc();
        T.True(clock.Elapsed.TotalSeconds < 15 * T.Slower, $"worked out in {clock.Elapsed.TotalSeconds:0.0} s");
        var both = new Dictionary<(int, int), int>();
        var group = new double[3, 11];
        for (int r = 0; r < n; r++)
        {
            var key = ((int)(r * 7919L % 5003), r % 3);
            both[key] = both.GetValueOrDefault(key) + 1;
            for (int above = 0; above < r % 11; above++) group[r % 3, above] += r % 11;
        }
        bool right = true;
        for (int r = 0; r < n && right; r++)
        {
            int key = (int)(r * 7919L % 5003);
            count[key] = count.GetValueOrDefault(key) + 1;
            right = b.S.GetValue(r, 3).Number == both[(key, r % 3)] && b.S.GetValue(r, 4).Number == count[key] && b.S.GetValue(r, 5).Number == group[r % 3, r % 11] &&
                    b.S.IsUsable(r, 3) && b.S.IsUsable(r, 4) && b.S.IsUsable(r, 5);
            T.True(right, $"row {r + 1}: {Book.Show(b.S.GetValue(r, 3))}, {Book.Show(b.S.GetValue(r, 4))}, {Book.Show(b.S.GetValue(r, 5))}");
        }
    }
}
