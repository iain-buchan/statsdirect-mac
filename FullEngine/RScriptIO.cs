using System;
using RoundTripNumber = StatsDirect.Formulas.RoundTripNumber;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using StatsDirect.Data;
using StatsDirect.R;
using StatsDirect.Templates;
using StatsDirect.UI;
using StatsDirect.Utilities;

// The R script of a result, written by the engine's RScriptWriter (shared with Windows) from the record of the run
// (RunRecord) that the report keeps. The native host supplies, for each frame the record points to and does not hold the
// values of, the cells as they stand now: from the open grid, or from the workbook file it opened through the engine.
// Request: {"record": <the record object, or its JSON text>, "title": "<entry title or null>",
//           "frames": [{"name": "data", "columns": [{"title": "x", "values": ["text", …], "kinds": ["number", …],
//                      "serials": [the number of each date or time, null for another cell; left out where the column has none]}, …]}
//                     | {"name": "data", "unavailable": "<reason>"}, …]}
// Response: {"text", "hasRecipe", "detail", "dataUnavailable", "asked": [the pointer frames the writer asked for, in order],
//            "relocate": [{"frame", "name", "column", "place", "firstRow", "lastRow", "hasTitle", "sheet"}, …]}
// A column whose hash no longer matches may have moved along the sheet (output columns written to its left, a column inserted or
// removed by hand): as the Windows FrameReader does with ColumnLocator, the entry looks for it by hash and title one column at a time to
// the right and the left, within 64 columns, among the "candidateSets" the host supplies with the frame, scoped to the worksheet,
// exact rows and heading rule. When the frame carries no candidates, "relocate" lists the columns to look for by the frame's
// "index" and the column's place within it, and the host supplies them in a second call. A column found elsewhere takes its new place
// (the script's comment gives it) and is marked moved; one found nowhere is marked changed.
// or {"error"}. The values go through HostParameters.ReadFrame under the frame's recorded acquisition mode, as the original
// run's did, so RunRecord.Hash of the variable equals the recorded hash exactly when the cells are unchanged (the Windows
// FrameReader reads the grid the same way); a column whose hash differs is marked Changed and the script notes it.
// A request {"recipes": [<a record object, or its JSON text>, …]} asks only which of the records the shared recipes cover, and reads no
// data: {"recipes": [true, false, …]} in the request's order, each the HasRecipe the writer would give that record (RRecipes.Find of the
// record). A follow-on whose recipe depends on the analysis it continued (the regression ANOVA, the principal components and dose-response
// follow-ons) has one only when its record names that analysis or lets the writer infer it, so a saved result that does not is offered
// its data and settings rather than a continuation, as the Windows report's menu offers it. A record that cannot be read has none.
public static partial class RScriptIO {
    static readonly JsonSerializerOptions json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, Converters = { new RoundTripNumber.Converter() } };
    public static string Execute(string text) {
        try {
            using var request = JsonDocument.Parse(text);
            var root = request.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("rSession", out var rSession)) return RSessionFile.Execute(rSession);
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("notebookImport", out _)) return ExecuteNotebookImport(root);
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("notebook", out _)) return ExecuteNotebook(root);
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("recipes", out var records)) {
                if (records.ValueKind != JsonValueKind.Array) throw new Exception("The request's recipes are not a list of records.");
                return JsonSerializer.Serialize(new { recipes = records.EnumerateArray().Select(RecordHasRecipe).ToArray() }, json);
            }
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("propensity", out var design)) return RecordPropensity(design);
            // {"propensitySheet": "<the JSON text of the worksheet>"} gives {"text": "<that of the worksheet as the page is to have it, or null: as it was given>"}
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("propensitySheet", out var page)) return JsonSerializer.Serialize(new { text = PropensityRecord.Settled(page.GetString()) }, json);
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("record", out var given)) throw new Exception("The request names no record of a run.");
            using var parsed = given.ValueKind == JsonValueKind.String ? JsonDocument.Parse(given.GetString() ?? "") : null;
            var record = parsed != null ? parsed.RootElement : given;
            if (record.ValueKind != JsonValueKind.Object) throw new Exception("The record of the run is not a JSON object.");
            string title = root.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            // the frames the host supplies, by input name and in order: a frame asked once per pass of a loop (the groups of a survival
            // plot) is several inputs of one name, and the writer reads them in the record's order, so each read takes the next supplied
            var frames = new Dictionary<string, Queue<JsonElement>>();
            if (root.TryGetProperty("frames", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var frame in list.EnumerateArray()) {
                    var name = RScriptWriter.Text(frame, "name");
                    if (name == null) continue;
                    if (!frames.TryGetValue(name, out var queue)) frames[name] = queue = new Queue<JsonElement>();
                    queue.Enqueue(frame);
                }
            RuntimeHelpers.RunClassConstructor(typeof(Exports).TypeHandle);
            _ = SdApplication.SoleInstance;
            var asked = new List<string>();
            var relocate = new List<object>();
            var taken = new Dictionary<string, int>();
            var lengths = new HashSet<int>();
            RScript script;
            // Match the original acquisition in HostParameters. Only the control chart's X axis
            // uses calendar labels in preference to the numeric values of date cells.
            bool controlPlot = RScriptWriter.Text(record, "operation") == "ControlPlot";
            lock (EngineExecution.Gate) script = RScriptWriter.Write(record, title,
                pointer => Read(pointer, frames, asked, relocate, taken, lengths, controlPlot && pointer.Name == "X"));
            return JsonSerializer.Serialize(new { text = script.Text, hasRecipe = script.HasRecipe, detail = script.Detail, dataUnavailable = script.DataUnavailable, asked, relocate }, json);
        } catch (Exception ex) { return JsonSerializer.Serialize(new { error = ex.Message }, json); }
    }
    // Whether the shared recipes hold the one the writer would write this record's script from (RRecipes.Find of the record, which
    // Write's HasRecipe reports): the record as an object or as its JSON text. The manifest is only read, so this does not wait at the
    // engine's gate behind a running analysis. Anything unreadable has no recipe: text that is not JSON, a value that is not an object,
    // and parameters that are not an object, where the shared routing would otherwise throw.
    static bool RecordHasRecipe(JsonElement record) {
        try {
            RuntimeHelpers.RunClassConstructor(typeof(Exports).TypeHandle);
            using var parsed = record.ValueKind == JsonValueKind.String ? JsonDocument.Parse(record.GetString() ?? "") : null;
            return RRecipes.Find(parsed != null ? parsed.RootElement : record) != null;
        } catch (Exception) { return false; }
    }
    // The recipe flag of a run in hand, for the completed snapshot: by the record it left, as above, and by the operation alone for a
    // run that left none (the report offers no R command for such a result, so the flag then says only whether the method has a recipe).
    public static bool HasRecipe(string record, string operation) {
        try {
            RuntimeHelpers.RunClassConstructor(typeof(Exports).TypeHandle);
            if (string.IsNullOrEmpty(record)) return RRecipes.Has(operation);
            using var parsed = JsonDocument.Parse(record);
            return RecordHasRecipe(parsed.RootElement);
        } catch (Exception) { return false; }
    }
    // The record of a design or result from the Propensity Scores and Regression tab, for the report that is to keep it:
    // {"propensity": {"spec": "<the JSON text of the page's settings>", "path": "<the workbook's path, or its name when it has none>",
    //                 "sheet": "<the JSON text of the worksheet as the page was given it>"}} gives {"record": "<JSON text>"},
    // or {"refused": "<why, in words for the user>"} for a design that cannot be recorded.
    // The settings and the worksheet cross as the text that their pages wrote, so that no number is rounded on the way.
    static string RecordPropensity(JsonElement design) {
        RuntimeHelpers.RunClassConstructor(typeof(Exports).TypeHandle);
        using var given = JsonDocument.Parse(design.GetProperty("sheet").GetString());
        var sheet = given.RootElement;
        var columns = sheet.GetProperty("columns").EnumerateArray().Select(c => new PropensityRecord.Column(
            c.GetProperty("letter").GetString(), c.GetProperty("name").GetString(), c.GetProperty("values"))).ToArray();
        using var spec = JsonDocument.Parse(design.GetProperty("spec").GetString());
        try {
            return JsonSerializer.Serialize(new { record = PropensityRecord.Create(spec.RootElement,
                design.GetProperty("path").GetString(), sheet.GetProperty("sheet").GetString(), columns) }, json);
        } catch (System.IO.InvalidDataException refusal) { return JsonSerializer.Serialize(new { refused = refusal.Message }, json); }
    }
    readonly record struct CandidateSpan(string Sheet, int FirstRow, int LastRow, bool HasTitle);

    // The values of a pointer frame from what the host supplied, with the Windows FrameReader's wording when they cannot be read.
    // `lengths`: the numbers of rows of the columns that were read before, in the record's order.
    static FrameValues Read(FramePointer pointer, Dictionary<string, Queue<JsonElement>> frames, List<string> asked, List<object> relocate, Dictionary<string, int> taken, HashSet<int> lengths, bool sequenceDates) {
        asked.Add(pointer.Name ?? "");
        if (pointer.Columns.Count == 0) return new FrameValues { Unavailable = "the record names no columns" };
        string file = string.IsNullOrEmpty(pointer.Path) ? pointer.File : pointer.Path;
        if (pointer.Name == null || !frames.TryGetValue(pointer.Name, out var queue) || queue.Count == 0) return new FrameValues { Unavailable = $"the workbook {pointer.File} is not open and was not found at {file}" };
        var frame = queue.Dequeue();
        // the frame's place among those the host supplied: its own "index", else its ordinal among those of its name
        int ordinal = taken.TryGetValue(pointer.Name, out int n) ? n : 0; taken[pointer.Name] = ordinal + 1;
        int frameIndex = frame.TryGetProperty("index", out var given) && given.ValueKind == JsonValueKind.Number ? given.GetInt32() : ordinal;
        if (RScriptWriter.Text(frame, "unavailable") is string reason) return new FrameValues { Unavailable = reason };
        string mismatch = $"sheet {pointer.Sheet} of {pointer.File} no longer gives {pointer.Columns.Count} columns at the recorded place";
        if (!frame.TryGetProperty("columns", out var columns) || columns.ValueKind != JsonValueKind.Array || columns.GetArrayLength() != pointer.Columns.Count) return new FrameValues { Unavailable = mismatch };
        // Propensity Scores and Regression keeps whole worksheet columns by row number, text and blanks included.
        if (pointer.Mode == PropensityRecord.Mode) return PropensityRecord.Read(pointer, columns);
        if (!Enum.TryParse(pointer.Mode, out DataAcquisitionMode mode) || mode == DataAcquisitionMode.NotSet) mode = DataAcquisitionMode.NumericReplaceMissing;
        var input = new { preserveRows = true, source = pointer.File + " / " + pointer.Sheet,
            columns = columns.EnumerateArray().Select((c, i) => Column(c, RScriptWriter.Text(c, "title") ?? pointer.Columns[i].Title ?? "")).ToArray() };
        DataFrame read;
        try { read = HostParameters.ReadFrame(JsonSerializer.SerializeToElement(input), mode, null, sequenceDates, true, endAtData: true); }
        catch (Exception ex) { return new FrameValues { Unavailable = ex.Message }; }
        if (read == null || read.VariableCount != pointer.Columns.Count) return new FrameValues { Unavailable = mismatch };
        // A worksheet column can hold two inputs at different row spans. Looking it up by column alone
        // would supply the wrong values to at least one input after an insertion moved both.
        static Dictionary<int, JsonElement> Candidates(JsonElement list) {
            var result = new Dictionary<int, JsonElement>();
            if (list.ValueKind == JsonValueKind.Array)
                foreach (var candidate in list.EnumerateArray())
                    if (candidate.TryGetProperty("column", out var place) && place.ValueKind == JsonValueKind.Number && place.TryGetInt32(out int index))
                        result[index] = candidate;
            return result;
        }
        var scoped = new Dictionary<CandidateSpan, Dictionary<int, JsonElement>>();
        bool searched = frame.TryGetProperty("candidateSets", out var sets) && sets.ValueKind == JsonValueKind.Array;
        if (searched)
            foreach (var set in sets.EnumerateArray()) {
                if (RScriptWriter.Text(set, "sheet") is string sheet && set.GetProperty("firstRow").TryGetInt32(out int first)
                    && set.GetProperty("lastRow").TryGetInt32(out int last))
                    scoped[new CandidateSpan(sheet, first, last, set.GetProperty("hasTitle").ValueKind == JsonValueKind.True)] = Candidates(set.GetProperty("columns"));
            }
        // Keep accepting frames supplied by older callers of the engine bridge.
        var legacy = !searched && frame.TryGetProperty("candidates", out var supplied) ? Candidates(supplied) : new Dictionary<int, JsonElement>();
        IVariable Alone(object column) {
            try {
                var one = new { preserveRows = true, source = pointer.File + " / " + pointer.Sheet, columns = new[] { column } };
                var alone = HostParameters.ReadFrame(JsonSerializer.SerializeToElement(one), mode, null, sequenceDates, true, endAtData: true);
                return alone != null && alone.VariableCount > 0 ? alone.Variables[0] : null;
            } catch (Exception) { return null; }
        }
        var readAt = new Dictionary<(CandidateSpan Span, int Column), (IVariable Variable, int Rows, JsonElement Cells)>();
        (IVariable Variable, int Rows, JsonElement Cells) ReadAt(CandidateSpan span, int index) {
            if (readAt.TryGetValue((span, index), out var known)) return known;
            IVariable variable = null;
            int rows = 0;
            JsonElement cells = default;
            var candidates = searched ? scoped.GetValueOrDefault(span) : legacy;
            if (candidates != null && candidates.TryGetValue(index, out var candidate)) {
                cells = candidate;
                rows = candidate.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Array ? values.GetArrayLength() : 0;
                variable = Alone(Column(candidate, RScriptWriter.Text(candidate, "title") ?? ""));
            }
            return readAt[(span, index)] = (variable, rows, cells);
        }
        var result = new FrameValues();
        int[] own = columns.EnumerateArray().Select(c => c.TryGetProperty("values", out var v) && v.ValueKind == JsonValueKind.Array ? v.GetArrayLength() : 0).ToArray();
        lengths.UnionWith(read.Variables.Select(variable => variable.Length));
        (object[] Values, string Hash) ValuesAtSpan(IVariable variable, int count, string expectedHash) {
            object[] values = RunRecord.Values(variable);
            // Legacy acquisitions can extend to the frame's last data row. A narrower pointer ends at its supplied cells.
            if (mode == DataAcquisitionMode.CategoryReplaceMissing && values.Length > count) values = values.Take(count).ToArray();
            string hash = RunRecord.Hash(values);
            // The columns end where their data do, as they are acquired (HostParameters.EndsAtData). StatsDirect for Mac up to 1.2.11 kept
            // every row selected below the data, except of a rectangle of categories, and its records hash those missing rows too. Since the
            // engine of 5.4.35 a further column of groups has a missing one in each row that the columns before it have. Only a matching
            // hash proves how many rows were acquired, and then those are the values the analysis used.
            // The record hashes an empty vector and a single missing cell identically. Its one-cell span resolves that case.
            if (HostParameters.EndsAtData(mode) && values.Length < count && expectedHash != null &&
                (hash != expectedHash || count == 1))
                foreach (int rows in lengths.Append(count).Where(rows => rows > values.Length && rows <= count).Distinct()) {
                    // Those analyses had a blank row of a text column as empty text, and of any other column as a missing value. Both hash alike.
                    var full = values.Concat(Enumerable.Repeat<object>(variable is StringVariable ? "" : null, rows - values.Length)).ToArray();
                    string fullHash = RunRecord.Hash(full);
                    if (fullHash == expectedHash) return (full, fullHash);
                }
            return (values, hash);
        }
        // Check the same label spellings at the recorded address and at every candidate address.
        // Only the original record's hash can select an older representation.
        (object[] Values, string Hash) RecordedValues(IVariable variable, int count, string expectedHash, JsonElement cells) {
            var found = ValuesAtSpan(variable, count, expectedHash);
            if (expectedHash == null || found.Hash == expectedHash || variable is DoubleVariable) return found;
            foreach (bool dates in new[] { false, true }) {
                if (Alone(Column(cells, variable.Title, true, dates)) is not IVariable earlier) continue;
                var labels = ValuesAtSpan(earlier, count, expectedHash);
                if (labels.Hash == expectedHash) return labels;
            }
            return found;
        }
        // The analysis had the columns without the rounding of the worksheet's arithmetic. A record from before the engine of 5.4.35 hashes them with it.
        object[][] settled = null;
        (object[] Values, string Hash) AsUsed(IVariable variable, int count, string expectedHash, int place, JsonElement cells) {
            var found = RecordedValues(variable, count, expectedHash, cells);
            if (expectedHash == null || found.Hash == expectedHash) return found;
            object[] taken = RunRecord.Settled(new[] { found.Values })[0];
            if (RunRecord.Hash(taken) == expectedHash) return (taken, expectedHash);
            // or beside the columns that it was selected with, as the analysis had it
            taken = RunRecord.Settled(read.Variables.Select((beside, j) => j == place ? found.Values : ValuesAtSpan(beside, own[j], null).Values))[place];
            return RunRecord.Hash(taken) == expectedHash ? (taken, expectedHash) : found;
        }
        var pending = new List<(int Column, object Request)>();   // this frame's columns to look for, held until the padding rule below has been tried
        for (int i = 0; i < read.VariableCount; i++) {
            int place = i;
            var variable = read.Variables[i];
            var column = pointer.Columns[i];
            bool moved = false;
            var (values, hash) = RecordedValues(variable, own[i], column.Hash, columns[i]);
            if (column.Hash != null && hash != column.Hash) {
                settled ??= RunRecord.Settled(read.Variables.Select((one, j) => ValuesAtSpan(one, own[j], null).Values));
                if (RunRecord.Hash(settled[i]) == column.Hash) (values, hash) = (settled[i], column.Hash);
            }
            if (column.Hash != null && hash != column.Hash) {
                if (searched || legacy.Count > 0) {
                    var span = new CandidateSpan(column.Sheet ?? pointer.Sheet, column.FirstRow, column.LastRow, column.HasTitle);
                    int? found = ColumnLocator.Find(column, index => {
                        if (index == column.Column) return (variable.Title, hash);
                        var candidate = ReadAt(span, index);
                        return candidate.Variable == null ? null : (candidate.Variable.Title, AsUsed(candidate.Variable, candidate.Rows, column.Hash, place, candidate.Cells).Hash);
                    });
                    if (found != null && found != column.Column) {
                        var candidate = ReadAt(span, found.Value);
                        if (candidate.Variable != null) {
                            variable = candidate.Variable;
                            (values, hash) = AsUsed(variable, candidate.Rows, column.Hash, place, candidate.Cells);
                            column.Column = found.Value;   // the pointer now names the column's new place, which the script's comment gives
                            moved = true;
                        }
                    }
                } else
                    pending.Add((i, new { frame = frameIndex, name = pointer.Name, column = i, place = column.Column, firstRow = column.FirstRow, lastRow = column.LastRow, hasTitle = column.HasTitle, sheet = column.Sheet ?? pointer.Sheet }));
            }
            result.Columns.Add(new ColumnValues {
                Title = string.IsNullOrEmpty(column.Title) ? variable.Title : column.Title,
                Values = values,
                Changed = column.Hash != null && hash != column.Hash,
                Moved = moved
            });
        }
        // As the Windows reader does from 5.3.9 (StatsDirectUI/UI/FrameReader.cs, FrameReader.Read): a record saved before 5.3.7 kept the
        // padding of unequal columns, accepted at the selection, as pointers, and the hash of each shorter column takes in the missing values
        // that padded it to the longest. Such columns are padded so again, and are the values the analysis used only if every one of them
        // then has its recorded hash; the host is then not asked to look for them elsewhere. (No columns: nothing is the longest.)
        int longest = result.Columns.Count == 0 ? 0 : result.Columns.Max(c => c.Values.Length);
        List<int> shorter = Enumerable.Range(0, result.Columns.Count).Where(i => result.Columns[i].Changed && result.Columns[i].Values.Length < longest).ToList();
        List<object[]> padded = shorter.Select(i => result.Columns[i].Values.Concat(new object[longest - result.Columns[i].Values.Length]).ToArray()).ToList();
        if (shorter.Count > 0 && shorter.Select((i, j) => RunRecord.Hash(padded[j]) == pointer.Columns[i].Hash).All(same => same)) {
            for (int j = 0; j < shorter.Count; j++) {
                result.Columns[shorter[j]].Values = padded[j];
                result.Columns[shorter[j]].Changed = false;
            }
            pending.RemoveAll(p => shorter.Contains(p.Column));
        }
        relocate.AddRange(pending.Select(p => p.Request));
        lengths.UnionWith(result.Columns.Select(column => column.Values.Length));
        if (result.Columns.All(column => column.Values.Length == 0))
            return new FrameValues { Unavailable = "Enter at least one observation." };
        return result;
    }
    // A column as ReadFrame takes it, from the cells that the host read. `earlier` gives the dates and times the text that they had in
    // labels in StatsDirect for Mac up to 1.3.0, 2020-06-05 00:00:00 for 2020-06-05 and 1.01:30:00 for 25:30:00, which its records hash.
    // The labels of records from before 1.4.0 are the texts of the cells, also for a number that its cell shows otherwise (`stored`).
    static object Column(JsonElement given, string title, bool stored = false, bool earlier = false) {
        var values = given.TryGetProperty("values", out var cells) && cells.ValueKind == JsonValueKind.Array ? cells.EnumerateArray().Select(Cell).ToArray() : Array.Empty<string>();
        bool known = given.TryGetProperty("kinds", out var kinds) && kinds.ValueKind == JsonValueKind.Array && kinds.GetArrayLength() == values.Length;
        if (earlier && known)
            values = values.Zip(kinds.EnumerateArray(), (text, kind) => kind.GetString() switch {
                "datetime" when text.Length == 10 => text + " 00:00:00",
                "timespan" when WorkbookIO.TryDuration(text, out var span) => span.ToString("c", CultureInfo.InvariantCulture),
                _ => text
            }).ToArray();
        var column = new Dictionary<string, object> { ["title"] = title, ["values"] = values };
        if (given.TryGetProperty("date1904", out var epoch) && epoch.ValueKind == JsonValueKind.True) column["date1904"] = true;
        if (given.TryGetProperty("serials", out var serials) && serials.ValueKind == JsonValueKind.Array) column["serials"] = serials;
        if (known && !stored) column["textRows"] = kinds.EnumerateArray().Select((kind, row) => (kind, row)).Where(cell => cell.kind.GetString() == "text").Select(cell => cell.row).ToArray();
        return column;
    }
    // A cell as the grid's text: a string as it is; a number, a flag or nothing given typed is written as the grid would show it.
    static string Cell(JsonElement value) => value.ValueKind switch {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.TryGetDouble(out double d) ? RoundTripNumber.Text(d) : value.GetRawText(),
        JsonValueKind.True => "TRUE",
        JsonValueKind.False => "FALSE",
        _ => ""
    };
    [UnmanagedCallersOnly]
    public static IntPtr Invoke(IntPtr input) => Marshal.StringToCoTaskMemUTF8(Execute(Marshal.PtrToStringUTF8(input) ?? "{}"));
    [UnmanagedCallersOnly]
    public static void Free(IntPtr result) => Marshal.FreeCoTaskMem(result);
}
