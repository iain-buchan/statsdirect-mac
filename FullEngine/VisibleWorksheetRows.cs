using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// The grid sends physical Excel row numbers, the engine uses zero-based indices.
// Validate once before acquisition, including column lengths (a trailing blank
// may later be trimmed by the acquisition mode).
internal static class VisibleWorksheetRows {
    public static int[] Read(JsonElement range, int first, int last) {
        if (!range.TryGetProperty("visibleRows", out var rows)) return null;
        const string invalid = "The visible worksheet rows do not match the selected data. Select the data again.";
        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > last-first+1) throw new ArgumentException(invalid);
        int previous = first-1, i = 0;
        var result = new int[rows.GetArrayLength()];
        foreach (var value in rows.EnumerateArray()) {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var row) || row <= previous || row > last)
                throw new ArgumentException(invalid);
            result[i++] = row-1;
            previous = row;
        }
        return result;
    }

    // Preserve the Windows record and hashes. Decorate only pointers associated
    // with an accepted mapped acquisition, in prompt order, including follow-ons.
    public static string Attach(string json, List<OperationJob.InputRecord> history) {
        var answers = history.Where(h => h.Name != null && h.Value is JsonElement input &&
            input.ValueKind == JsonValueKind.Object && input.TryGetProperty("columns", out _)).ToList();
        if (!answers.Any(a => Mapped((JsonElement)a.Value))) return json;
        var root = JsonNode.Parse(json);
        if (root?["inputs"] is not JsonArray inputs) return json;
        foreach (var item in inputs) {
            if ((string)item?["kind"] != "frame" || item["columns"] is not JsonArray columns) continue;
            int pos = answers.FindIndex(a => a.Name == (string)item["name"]);
            if (pos < 0) continue;
            var input = (JsonElement)answers[pos].Value;
            answers.RemoveAt(pos);
            if (!Mapped(input)) continue;
            // Acquisition preserves pointer order. Consume each slice once, even if
            // two selections start at exactly the same row of the same column.
            var remaining = input.TryGetProperty("slices", out var slices)
                ? slices.EnumerateArray().ToList() : null;
            foreach (var column in columns) {
                if (column?["rows"] is not JsonArray bounds || column["column"] == null) continue;
                int index = (int)column["column"]-1;
                JsonElement map;
                if (remaining != null) {
                    var sourceIndex = remaining.FindIndex(s => s.GetProperty("column").GetInt32() == index &&
                        s.GetProperty("firstRow").GetInt32() == (int)bounds[0]);
                    if (sourceIndex < 0) continue;
                    var slice = remaining[sourceIndex];
                    remaining.RemoveAt(sourceIndex);
                    if (!slice.TryGetProperty("visibleRows", out map)) continue;
                } else if (!input.GetProperty("range").TryGetProperty("visibleRows", out map)) continue;
                var result = new JsonArray();
                int end = (int)bounds[1];
                foreach (var row in map.EnumerateArray()) {
                    int r = row.GetInt32();
                    if (r > end) break;
                    result.Add(r);
                }
                if (result.Count == 0) continue;
                column["visibleRows"] = result;
                column["contiguousSource"] = false;
            }
        }
        return root.ToJsonString();
    }

    static bool Mapped(JsonElement input) =>
        input.TryGetProperty("range", out var r) && r.ValueKind == JsonValueKind.Object && r.TryGetProperty("visibleRows", out _) ||
        input.TryGetProperty("slices", out var slices) && slices.ValueKind == JsonValueKind.Array &&
            slices.EnumerateArray().Any(s=>s.ValueKind == JsonValueKind.Object && s.TryGetProperty("visibleRows", out _));

    // No workbook text is interpolated into code. Use numeric row runs only.
    public static string Comment(JsonElement record) {
        if (!record.TryGetProperty("inputs", out var inputs) || inputs.ValueKind != JsonValueKind.Array) return "";
        var text = new StringBuilder();
        foreach (var input in inputs.EnumerateArray()) {
            if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty("columns", out var cols) || cols.ValueKind != JsonValueKind.Array) continue;
            foreach (var col in cols.EnumerateArray()) {
                if (col.ValueKind != JsonValueKind.Object || !col.TryGetProperty("visibleRows", out _)) continue;
                var rows = Read(col,1,1048576);
                text.Append("# Visible worksheet rows (column ").Append(col.GetProperty("column").GetInt32()).Append("): ");
                for (int i=0; i<rows.Length; i++) {
                    if (i>0) text.Append(", ");
                    int first = rows[i];
                    while (i+1 < rows.Length && rows[i+1] == rows[i]+1) i++;
                    text.Append(first+1);
                    if (rows[i] != first) text.Append('–').Append(rows[i]+1);
                }
                text.Append('\n');
            }
        }
        return text.ToString();
    }
}
