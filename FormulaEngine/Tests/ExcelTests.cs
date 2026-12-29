using System.Text.Json;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// Excel's own answers: made-up workbooks that Excel worked out and saved. Every formula in them is worked out here, and
/// what Excel stored is the answer to give.
/// </summary>
static class ExcelTests
{
    public static void All()
    {
        T.Run("a clinic's workbook that Excel saved: 172 formulas on three worksheets", () => Saved("excel-clinic.json", 172));
        T.Run("a workbook of everyday formulas that Excel saved: 312 formulas", () => Saved("excel-everyday.json", 312));
    }

    static void Saved(string file, int formulas)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file)));
        // Opened with Excel's results, each of which must be confirmed, and opened without, so that what is shown is
        // this engine's own.
        foreach (bool withResults in new[] { true, false })
        {
            var builder = new FormulaSession.Builder();
            var saved = new List<(Sheet Sheet, int Row, int Col, JsonElement Value, string Formula)>();
            foreach (var part in json.RootElement.GetProperty("sheets").EnumerateArray())
            {
                var sheet = builder.AddSheet(part.GetProperty("name").GetString()!);
                foreach (var cell in part.GetProperty("cells").EnumerateObject())
                {
                    var (row, col) = Place(cell.Name);
                    if (cell.Value.TryGetProperty("formula", out var formula))
                    {
                        saved.Add((sheet, row, col, cell.Value.GetProperty("saved"), formula.GetString()!));
                        if (withResults) Add(builder, sheet, row, col, cell.Value.GetProperty("saved"), formula.GetString());
                        else builder.AddCell(sheet, row, col, 0, double.NaN, null, formula.GetString());
                    }
                    else Add(builder, sheet, row, col, cell.Value.GetProperty("value"), null);
                }
            }
            foreach (var name in json.RootElement.GetProperty("names").EnumerateArray())
                builder.DefineName(name.GetProperty("name").GetString()!, "=" + name.GetProperty("ref").GetString());
            var session = builder.Finish();
            T.Same(session.FormulaCells, formulas, "formulas");
            T.Same(session.Differences, 0, "results of Excel's that are not confirmed");
            foreach (var (sheet, row, col, value, formula) in saved)
            {
                string where = $"{sheet.Name}, row {row + 1}, column {col + 1}, ={formula}";
                T.True(sheet.GetState(row, col).Usable, where + " is for use");
                if (value.ValueKind == JsonValueKind.Number) T.Near(sheet.GetNumber(row, col), value.GetDouble(), 1e-14, where);
                else T.Same(sheet.GetValue(row, col).ToString(), value.ToString(), where);
            }
        }
    }

    static void Add(FormulaSession.Builder builder, Sheet sheet, int row, int col, JsonElement value, string? formula)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Number: builder.AddCell(sheet, row, col, 1, value.GetDouble(), null, formula); break;
            case JsonValueKind.String: builder.AddCell(sheet, row, col, 2, double.NaN, value.GetString(), formula); break;
            case JsonValueKind.True or JsonValueKind.False: builder.AddCell(sheet, row, col, 5, double.NaN, value.GetBoolean() ? "TRUE" : "FALSE", formula); break;
            default: throw new InvalidDataException("a value of a kind these workbooks do not hold");
        }
    }

    static (int Row, int Col) Place(string cell)
    {
        int i = 0, col = 0;
        while (char.IsAsciiLetterUpper(cell[i])) col = col * 26 + cell[i++] - 'A' + 1;
        return (int.Parse(cell.AsSpan(i), System.Globalization.CultureInfo.InvariantCulture) - 1, col - 1);
    }
}
