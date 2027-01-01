using System.Globalization;
using System.Text.Json;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// SUBTOTAL and AGGREGATE where rows are hidden and where totals stand inside the range, beside Excel's own answers
/// (excel-subtotal.txt, Excel for Mac 16.118.1, ordinary formulas). The comparison at the edges of Excel's rules
/// (EdgeTests) has no hidden rows and no totals inside totals. This one has eight layouts of one worksheet: rows hidden
/// by hand, by a filter, by both, with the errors and the totals among them. Every function number and every option of
/// both functions is asked on each, from the worksheet itself and from a second one. Every number is for use.
/// </summary>
static class SubtotalTests
{
    const double LastDigits = 1e-12;

    public static void All() => T.Run("totals that leave rows out, beside Excel's answers", Beside);

    static bool Agrees(in Value here, string there)
    {
        if (there == "(nothing)") return here.IsEmpty || (here.IsText && here.Text.Length == 0);
        if (there[0] == '"') return here.IsText && here.Text == JsonSerializer.Deserialize<string>(there);
        if (there is "TRUE" or "FALSE") return here.IsBoolean && here.Boolean == (there == "TRUE");
        if (there[0] == '#') return here.IsError && Value.ErrorText(here.Error) == there;
        double want = double.Parse(there, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (!here.IsNumber) return false;
        if (here.Number == want || Value.To15(here.Number) == want) return true;
        return Math.Abs(here.Number - want) / Math.Max(Math.Abs(here.Number), Math.Abs(want)) <= LastDigits;
    }

    static void Beside()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "excel-subtotal.txt");
        var cells = new List<(int Row, int Col, string Kind, string Text)>();
        var layouts = new List<(string Name, bool Filtered, List<(int First, int Last)> Hidden)>();
        var cases = new Dictionary<string, List<(string Sheet, string At, string Formula, string There)>>();
        var holds = new Dictionary<string, List<(string At, string There)>>();
        foreach (string line in File.ReadLines(path))
        {
            string[] p = line.Split('\t');
            switch (p[0])
            {
                case "cell":
                {
                    var (row, col) = Book.At(p[1]);
                    cells.Add((row, col, p[2], p[3]));
                    break;
                }
                case "layout":
                {
                    var hidden = new List<(int First, int Last)>();
                    if (p[3] != "-")
                        foreach (string run in p[3].Split(';'))
                        {
                            string[] ends = run.Split(':');
                            int first = int.Parse(ends[0], CultureInfo.InvariantCulture) - 1;
                            hidden.Add((first, ends.Length > 1 ? int.Parse(ends[1], CultureInfo.InvariantCulture) - 1 : first));
                        }
                    layouts.Add((p[1], p[2] == "1", hidden));
                    cases[p[1]] = [];
                    holds[p[1]] = [];
                    break;
                }
                case "holds": holds[p[1]].Add((p[2], p[3])); break;
                case "case": cases[p[1]].Add((p[2], p[3], p[4], p[5])); break;
            }
        }
        T.True(layouts.Count >= 8 && cells.Count > 30, $"the list was read ({layouts.Count} layouts, {cells.Count} cells)");

        T.Covers("SUBTOTAL AGGREGATE");
        int same = 0, total = 0, numbers = 0;
        var unexpected = new List<string>();
        foreach (var (name, filtered, hidden) in layouts)
        {
            var book = new Workbook();
            var l = book.AddSheet("L");
            var f = book.AddSheet("F");
            // Only L is told its hidden rows: F holds no range that is read, and what a formula on F reads on L goes by L's rows.
            l.SetHiddenRows(hidden, filtered);
            foreach (var (row, col, kind, text) in cells)
                switch (kind)
                {
                    case "number": l.SetNumber(row, col, double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)); break;
                    case "boolean": l.SetBoolean(row, col, text == "true"); break;
                    case "string": l.SetText(row, col, JsonSerializer.Deserialize<string>(text)!); break;
                    default: l.SetFormula(row, col, "=" + text, FormulaKind.Ordinary); break;
                }
            foreach (var (sheet, at, formula, _) in cases[name])
            {
                var (row, col) = Book.At(at);
                (sheet == "L" ? l : f).SetFormula(row, col, formula, FormulaKind.Ordinary);
            }
            book.Recalculate();
            foreach (var (at, there) in holds[name])
            {
                var (row, col) = Book.At(at);
                Value here = l.GetValue(row, col);
                T.True(Agrees(here, there), $"{name}: {at} holds {there} there, {Book.Show(here)} here");
            }
            foreach (var (sheet, at, formula, there) in cases[name])
            {
                total++;
                var (row, col) = Book.At(at);
                var on = sheet == "L" ? l : f;
                Value here = on.GetValue(row, col);
                if (here.IsNumber) numbers++;
                if (Agrees(here, there) && on.IsUsable(row, col) == here.IsNumber) { same++; continue; }
                unexpected.Add($"{name}, {sheet}!{at} {formula}: {there} in Excel, {Book.Show(here)} here{(here.IsNumber && !on.IsUsable(row, col) ? ", for viewing only" : "")}");
            }
        }
        T.Note($"{total} formulas in {layouts.Count} layouts: {same} as Excel has them, {numbers} of them numbers for use.");
        if (Environment.GetEnvironmentVariable("SUBTOTAL_DIFFERENCES") is { Length: > 0 } file) File.WriteAllLines(file, unexpected);
        T.True(unexpected.Count == 0, $"{unexpected.Count} formulas differ: " + string.Join("; ", unexpected.Take(10)));
        T.True(total > 11_000 && numbers > 8000, "the formulas were asked, and most have a number for an answer");
    }
}
