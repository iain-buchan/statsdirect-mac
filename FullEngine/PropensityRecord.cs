using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using StatsDirect.R;
using RunRecord = StatsDirect.Templates.RunRecord;

namespace StatsDirect.UI;

// The Mac's copy of Windows' StatsDirectUI/Propensity/PropensityRecord.cs, whose worksheet is a SpreadsheetGear grid. Between
// the two marks below is Windows' text, unchanged (Tests/Propensity/test_shared.py compares it with the pinned source); after
// them, Create and Read do what Windows' do from the typed cells that the Mac's worksheet, or its reader of a closed workbook,
// supplies: a number, text or null for each row below the heading. The host has checked that the worksheet, its rows and the
// columns are visible (Grid/propensity-sheet.mjs, Sources/PropensityRecordReader.swift).
//
// The report stores the design choices and physical worksheet row numbers. No analysis values, ID vector, generated script or
// executable formula are saved. A design-only report has no pointer to the outcome data.
internal static class PropensityRecord
{
    // Windows' text starts
    internal const string Title = "Propensity Scores and Regression";
    // Keep the stored operation key so earlier reports can still open in R.
    internal const string Operation = "PropensityMatchedAnalysis";
    internal const string Mode = "PropensityRows";
    internal sealed record Term(string letter, string name, string kind, string[] levels);
    // Each pair comprises two zero-based indices into the complete-case rows,
    // in treated, control order. Older weighting records have no matching field.
    internal sealed record Matching(string order, double? caliper, int[][] pairs);
    internal sealed record Plan(string exposure, string treated, string control, string outcome,
        bool binary, string @event, string id, Term[] vars, string target, int[] interaction,
        bool includeEffect, int[] rows, Matching matching = null)
    {
        internal IEnumerable<string> Inputs()
        {
            yield return exposure;
            foreach (Term v in vars) yield return v.letter;
            if (includeEffect) yield return outcome;
        }
    }

    internal static int Index(string letter)
    {
        if (letter == null || letter.Length is < 1 or > 3 || letter.Any(c => c < 'A' || c > 'Z'))
            throw new InvalidDataException("Invalid worksheet column.");
        int column = 0;
        foreach (char c in letter) column = column * 26 + c - 'A' + 1;
        if (column > 16384) throw new InvalidDataException("Invalid worksheet column.");
        return column;
    }

    internal static Plan Parse(JsonElement settings)
    {
        var p = settings.Deserialize<Plan>();
        static bool Valid(string s) => !string.IsNullOrWhiteSpace(s) && !s.Contains('\0');
        if (p == null || p.target is not ("ATT" or "ATE" or "ATO") ||
            !Valid(p.treated) || !Valid(p.control) || p.treated == p.control ||
            (p.includeEffect && p.binary && !Valid(p.@event)) ||
            p.vars == null || p.vars.Length is < 1 or > 59 ||
            p.vars.Any(v => v == null || !Valid(v.name) || v.kind is not ("linear" or "quadratic" or "spline" or "factor") ||
                (v.kind == "factor" && (v.levels == null || v.levels.Length is < 2 or > 25 ||
                    !v.levels.All(Valid) || !v.levels.SequenceEqual(v.levels.Distinct().OrderBy(s => s, StringComparer.Ordinal))))) ||
            (p.interaction != null && (p.interaction.Length != 2 || p.interaction[0] == p.interaction[1] ||
                p.interaction.Any(k => k < 0 || k >= p.vars.Length))))
            throw new InvalidDataException("Check the treatment, terms and population before reporting this design.");
        if (p.rows == null || p.rows.Length is < 4 or > 50000 || p.rows[0] < 2 || p.rows[^1] > 50001 ||
            p.rows.Skip(1).Where((r, i) => r <= p.rows[i]).Any())
            throw new InvalidDataException("The analysis needs a single ordered set of worksheet rows.");
        if (p.matching is Matching match)
        {
            if (p.target != "ATT" || match.order is not ("largest" or "data") ||
                (match.caliper is double c && (!double.IsFinite(c) || c <= 0)) ||
                match.pairs == null || match.pairs.Length < (p.includeEffect ? 2 : 1) ||
                match.pairs.Length > p.rows.Length / 2)
                throw new InvalidDataException("Check the matching order, caliper and number of matched pairs.");
            int previous = -1;
            var used = new HashSet<int>();
            foreach (var pair in match.pairs)
            {
                if (pair == null || pair.Length != 2 || pair[0] <= previous ||
                    pair.Any(i => i < 0 || i >= p.rows.Length || !used.Add(i)))
                    throw new InvalidDataException("Each matched person must appear exactly once in the matched pairs.");
                previous = pair[0];
            }
        }
        var letters = p.vars.Select(v => v.letter).Append(p.exposure).Append(p.outcome);
        if (!string.IsNullOrEmpty(p.id)) letters = letters.Append(p.id);
        if (letters.Select(Index).Distinct().Count() != letters.Count())
            throw new InvalidDataException("Select a different column for each role.");
        return p with
        {
            @event = p.includeEffect && p.binary ? p.@event : "",
            vars = p.vars.Select(v => v.kind == "factor" ? v : v with { levels = null }).ToArray()
        };
    }
    // Windows' text ends

    // One worksheet column as the page was given it (Windows' PropensitySheet.Column).
    internal sealed record Column(string letter, string name, JsonElement values);
    private static readonly JsonSerializerOptions Written = new() { Converters = { new StatsDirect.Formulas.RoundTripNumber.Converter() } };

    // The worksheet as the page gets it, from the text that Grid/propensity-sheet.mjs wrote. The rounding of the worksheet's
    // arithmetic is taken out of each column, as Windows' PropensitySheet does: a calculated 0.30000000000000004 and a typed 0.3 are
    // one group and one level. Null if nothing changes, as with typed values: the text that was read then serves as it is.
    internal static string Settled(string text)
    {
        using var given = JsonDocument.Parse(text);
        bool changed = false;
        object[] columns = given.RootElement.GetProperty("columns").EnumerateArray().Select(column =>
        {
            object[] values = Cells(column.GetProperty("values"), int.MaxValue), settled = RunRecord.Settled(new[] { values })[0];
            if (values.SequenceEqual(settled)) return (object)column;
            changed = true;
            return column.EnumerateObject().ToDictionary(p => p.Name, p => p.NameEquals("values") ? (object)settled : p.Value);
        }).ToArray();
        return !changed ? null : JsonSerializer.Serialize(
            given.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.NameEquals("columns") ? (object)columns : p.Value), Written);
    }

    // The record of a design or a result. `path` is the workbook's full path, or its name when it has never been saved, and
    // `sheet` and `columns` are the worksheet as it was read for the design now being reported.
    internal static string Create(JsonElement spec, string path, string sheet, IReadOnlyList<Column> columns)
    {
        Plan p = Parse(spec);
        string file = Path.GetFileName(path);
        object source = Path.IsPathFullyQualified(path) && File.Exists(path)
            ? new { file, path, modified = File.GetLastWriteTime(path).ToString("o", CultureInfo.InvariantCulture) }
            : new { file, unsaved = true };
        int end = p.rows[^1];
        var pointers = p.Inputs().Select(letter =>
        {
            var c = columns.SingleOrDefault(c => c.letter == letter);
            if (c == null || c.values.ValueKind != JsonValueKind.Array || c.values.GetArrayLength() < end - 1)
                throw new InvalidDataException("The worksheet has changed. Reload the data before reporting.");
            return new
            {
                title = c.name, column = Index(letter), rows = new[] { 1, end }, hasTitle = true,
                contiguousSource = p.rows.Length == end - 1,
                hash = RunRecord.Hash(Cells(c.values, end - 1))
            };
        }).ToArray();
        var frame = new { name = "study", kind = "frame", mode = Mode, file, path, sheet, columns = pointers };
        return JsonSerializer.Serialize(new
        {
            version = RunRecord.Version, operation = Operation, rootOperation = Operation,
            title = Title, run = DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
            source, inputs = new[] { frame }, parameters = p, values = new { }
        }, Written);
    }

    // The columns of a record as the worksheet holds them now, from the frame the host supplies:
    // {"columns": [{"heading": "<the text of row 1 now>", "values": [number, text or null for each row below it]}, ...]}.
    // Mixed frames keep their leading blanks and literal text. A missing entry in one column never shifts the others up a row.
    internal static FrameValues Read(FramePointer pointer, JsonElement supplied)
    {
        try
        {
            int end = pointer.Columns[0].LastRow;
            if (pointer.Columns.Count > 61 || end is < 5 or > 50001 || (long)(end - 1) * pointer.Columns.Count > 500000 ||
                supplied.GetArrayLength() != pointer.Columns.Count)
                throw new InvalidDataException();
            var result = new FrameValues();
            foreach (var (col, given) in pointer.Columns.Zip(supplied.EnumerateArray()))
            {
                if (!col.HasTitle || col.FirstRow != 1 || col.LastRow != end ||
                    col.Sheet != pointer.Sheet || col.Column is < 1 or > 16384)
                    throw new InvalidDataException();
                object[] values = Cells(given.GetProperty("values"), end - 1);
                if (values.Length != end - 1) throw new InvalidDataException();
                // A record from before the engine of 5.4.35 has the worksheet's own numbers, a later one those without the rounding of its arithmetic.
                if (col.Hash != RunRecord.Hash(values)) values = RunRecord.Settled(new[] { values })[0];
                string name = given.GetProperty("heading").GetString()?.Trim();
                result.Columns.Add(new ColumnValues
                {
                    Title = col.Title, Values = values,
                    Changed = name != col.Title || col.Hash != RunRecord.Hash(values)
                });
            }
            return result;
        }
        catch (Exception)
        {
            return new FrameValues { Unavailable = "Open the original worksheet with the analysis range visible." };
        }
    }

    // The first `count` cells as Windows' worksheet gives them: a finite number, text, or null for a blank cell.
    private static object[] Cells(JsonElement values, int count) => values.EnumerateArray().Take(count).Select(cell => cell.ValueKind switch
    {
        JsonValueKind.Null => (object)null,
        JsonValueKind.String => cell.GetString(),
        JsonValueKind.Number when cell.TryGetDouble(out double x) && double.IsFinite(x) => x,
        _ => throw new InvalidDataException("Check the worksheet values before reporting.")
    }).ToArray();
}
