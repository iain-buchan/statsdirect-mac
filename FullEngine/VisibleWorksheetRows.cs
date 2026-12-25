using System;
using System.Text.Json;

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
}
