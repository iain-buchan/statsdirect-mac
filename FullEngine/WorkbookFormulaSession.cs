using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using StatsDirect.Formulas;

// The formula engine of the worksheet page (FormulaEngine/StatsDirect.Formulas). Every .xlsx the reader opens gets a
// session of the engine, made from the very cells the reader found and handed over in memory; the reply to "open" says
// so in "formulaSession". The page sends that session each edit it makes (Grid/formula-session.mjs) and shows its
// results (Grid/engine-calculation.mjs). The page calculates nothing itself: where a workbook gets no session, its
// formulas are not calculated, and the file's results stand until something changes.
// With the environment variable STATSDIRECT_FORMULA_ENGINE set to "off" no session is made, and the reader replies as
// it did before there was an engine. The tests compare the two.
public static partial class WorkbookIO {
    static readonly bool formulaEngine = Environment.GetEnvironmentVariable("STATSDIRECT_FORMULA_ENGINE") != "off";
    static readonly ConcurrentDictionary<string, FormulaSession> formulaSessions = new();

    internal static FormulaSession FormulaSessionFor(string id) => formulaSessions.GetValueOrDefault(id ?? "");

    // What the page is told of the session, or of the reason there is none.
    static JsonNode OpenFormulaSession(string id, List<SheetData> sheets, CalculationInfo calculation, bool date1904, RegionSettings writes) {
        string declined = date1904 ? FormulaSession.Date1904Reason
            : calculation.Incomplete ? "Some workbook references require Excel." : null;
        if (declined != null) return new JsonObject { ["engine"] = "csharp", ["declined"] = declined };
        try {
            var builder = new FormulaSession.Builder(writes == null ? null : new Region(writes.Order, writes.MonthFirst, writes.Separator, writes.DecimalSeparator,
                writes.GroupingSeparator, writes.Currency, writes.CurrencyBehind, writes.Months));
            var bySheet = new Dictionary<string, StatsDirect.Formulas.Sheet>(StringComparer.OrdinalIgnoreCase);
            foreach (var data in sheets) {
                var sheet = builder.AddSheet(data.Name);
                bySheet[data.Name] = sheet;
                // Which rows the file hides, and whether a filter is at work on the worksheet: SUBTOTAL and AGGREGATE
                // turn on both, and the engine works neither out until it is told. The page tells every change after
                // this (Grid/formula-session.mjs). A run that is not on the worksheet: nothing is told, and nothing guessed.
                var hiddenRows = data.HiddenSpans.Where(span => !span.Columns).Select(span => (span.First, span.Last)).ToList();
                if (hiddenRows.All(run => run.First >= 0 && run.Last >= run.First && run.Last < StatsDirect.Formulas.Sheet.MaxRows))
                    sheet.SetHiddenRows(hiddenRows, calculation.ActiveFilters.Contains(data.Name));
                // Results that were on hold when StatsDirect last saved the workbook come back on hold.
                HashSet<(int, int)> held = null;
                foreach (var list in new[] { data.PriorArrayErrors, data.PriorFormulaErrors, data.PriorDifferences })
                    foreach (var cell in list) (held ??= new()).Add((cell[0], cell[1]));
                // The errors Excel added with array formulas are written into the cell as #VALUE!, which older
                // programs know, and recorded apart as what they are. The engine is given what they are.
                Dictionary<(int, int), string> richErrors = null;
                if (data.RichErrors != null)
                    foreach (var (row, col, errorType) in data.RichErrors)
                        if (RichErrorText(errorType) is string error) (richErrors ??= new())[(col, row)] = error;
                // How the file holds each formula: one at the head of a range the file names is an array formula of
                // the kind the reader found there, and any other formula is an ordinary one.
                Dictionary<(int, int), (FormulaKind Kind, int Rows, int Cols)> regions = null;
                if (data.FormulaRegions != null)
                    foreach (var region in data.FormulaRegions) {
                        bool range = region.LastRow >= region.FirstRow && region.LastColumn >= region.FirstColumn;
                        var entry = range
                            ? (FormulaSession.RegionKind(region.ArrayKind), region.LastRow - region.FirstRow + 1, region.LastColumn - region.FirstColumn + 1)
                            : (FormulaKind.NotRead, 1, 1);
                        // Two regions at one cell: the file does not say one thing about that formula.
                        if (!(regions ??= new()).TryAdd((region.FirstColumn, region.FirstRow), entry)) regions[(region.FirstColumn, region.FirstRow)] = (FormulaKind.NotRead, 1, 1);
                    }
                foreach (var column in data.Columns.Values) {
                    int nextText = 0, nextFormula = 0, nextExtra = 0;
                    for (int i = 0; i < column.Rows.Count; i++) {
                        string text = nextText < column.Texts.Count && column.Texts[nextText].Key == i ? column.Texts[nextText++].Value : null;
                        string formula = nextFormula < column.Formulas.Count && column.Formulas[nextFormula].Key == i ? column.Formulas[nextFormula++].Value : null;
                        string extra = nextExtra < column.Extras.Count && column.Extras[nextExtra].Key == i ? column.Extras[nextExtra++].Value : null;
                        if (richErrors != null && formula != null && column.Kinds[i] == 6 && richErrors.TryGetValue((column.Col, column.Rows[i]), out string richError))
                            text = richError;
                        var kind = (Kind: FormulaKind.Ordinary, Rows: 1, Cols: 1);
                        if (formula != null && regions != null && regions.TryGetValue((column.Col, column.Rows[i]), out var named)) kind = named;
                        builder.AddCell(sheet, column.Rows[i], column.Col, column.Kinds[i], column.Nums[i], text, formula,
                            held != null && formula != null && held.Contains((column.Col, column.Rows[i])), extra == SavedEmptyExtra,
                            kind.Kind, kind.Rows, kind.Cols);
                    }
                }
            }
            // Every name the file has, whatever its formula: the engine reads a name where a formula uses it, and leaves
            // that formula "not calculated" when it cannot follow the name. A name that belongs to one worksheet is
            // given with its worksheet, so that two worksheets may each have a name spelt the same. (Formulas are read
            // when the session is finished, so the names may come after the cells.)
            foreach (var name in calculation.Names) {
                StatsDirect.Formulas.Sheet scope = null;
                if (name.Sheet != null && !bySheet.TryGetValue(name.Sheet, out scope))
                    throw new InvalidOperationException("a name belongs to a worksheet that is not in the workbook");
                builder.DefineName(name.Name, name.Formula, scope);
            }
            var session = builder.Finish();
            formulaSessions[id] = session;
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer)) session.WriteOpening(writer);
            return JsonNode.Parse(buffer.WrittenSpan);
        } catch (Exception e) {
            // Whatever the engine makes of it, the workbook opens: its formulas are then not calculated.
            return new JsonObject { ["engine"] = "csharp", ["declined"] = "The formula engine could not open this workbook: " + e.Message };
        }
    }

    // A workbook that is in the page alone (a new one, one from a text or an R file, a values-only copy of another format)
    // gets its session with the first formula that the user types: the page sends its values as a snapshot, and then
    // tells the session of the formulas as of any edit (Grid/formula-session.mjs, begin).
    static object NewFormulaSession(Request request) {
        if (string.IsNullOrEmpty(request.Id) || originals.ContainsKey(request.Id)) throw new Exception("This workbook has a formula session of its own.");
        if (!formulaEngine) return WithFormulaSession(new { ok = true }, new JsonObject { ["engine"] = "csharp", ["declined"] = "" });
        List<SheetData> sheets;
        using (var stream = File.OpenRead(request.Snapshot)) sheets = ReadSnapshot(stream);
        return WithFormulaSession(new { ok = true }, OpenFormulaSession(request.Id, sheets, new CalculationInfo(), false, request.Region));
    }

    // [MS-XLSX] 2.3.6.1.3, Error Types: the rich value type "_error" carries an integer "errorType"; 8 is the Spill
    // error, shown as #SPILL! (2.3.6.1.3.7), and 13 the Calc error, shown as #CALC! (2.3.6.1.3.3). The other types
    // (a data type's field, a busy service and so on) are errors this engine never works out: the cell's own text stays.
    static string RichErrorText(int errorType) => errorType switch { 8 => "#SPILL!", 13 => "#CALC!", _ => null };

    // The error type of each rich value a cell names by its vm number. The values are in the Rich Value Data part, in
    // the order the metadata counts them, and each names its structure, which says where among its values the error
    // type stands ([MS-XLSX] 2.1.10 and 2.1.11). Anything not exactly as specified is left out, and that cell then
    // keeps the error the file wrote into it.
    static void ReadRichErrorTypes(ZipArchive zip, XElement relationships, Dictionary<int,int> richIndex, Dictionary<int,int> errorTypes) {
        const int limit = 4 * 1024 * 1024;
        const string relationship = "http://schemas.microsoft.com/office/2017/06/relationships/";
        XNamespace rd = "http://schemas.microsoft.com/office/spreadsheetml/2017/richdata";
        XElement Part(string type) {
            var links = relationships.Elements(PackageRel + "Relationship").Where(e => (string)e.Attribute("Type") == relationship + type).Take(2).ToArray();
            if (links.Length != 1 || (string)links[0].Attribute("TargetMode") is not (null or "Internal") ||
                (string)links[0].Attribute("Target") is not string target || target.Length == 0 ||
                target.StartsWith("//", StringComparison.Ordinal) || target.IndexOfAny([':', '\\', '?', '#']) >= 0) return null;
            string path = ResolveTarget(target);
            var entries = zip.Entries.Where(e => string.Equals(e.FullName, path, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (entries.Length != 1 || entries[0].Length > limit) return null;
            using var stream = entries[0].Open();
            using var xml = XmlReader.Create(stream, new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = limit });
            return XElement.Load(xml);
        }
        try {
            XElement values = Part("rdRichValue"), structures = Part("rdRichValueStructure");
            if (values?.Name != rd + "rvData" || structures?.Name != rd + "rvStructures") return;
            // Where the error type stands in each structure of errors; -1 for any other structure.
            var position = structures.Elements().Select(s => {
                if (s.Name != rd + "s" || (string)s.Attribute("t") != "_error") return -1;
                var keys = s.Elements().ToArray();
                if (keys.Any(k => k.Name != rd + "k")) return -1;
                var found = Enumerable.Range(0, keys.Length).Where(k => (string)keys[k].Attribute("n") == "errorType").Take(2).ToArray();
                return found.Length == 1 && (string)keys[found[0]].Attribute("t") == "i" ? found[0] : -1;
            }).ToArray();
            var records = values.Elements().ToArray();
            foreach (var (vm, index) in richIndex) {
                if (index < 0 || index >= records.Length || records[index].Name != rd + "rv") continue;
                if (!int.TryParse((string)records[index].Attribute("s"), NumberStyles.None, CultureInfo.InvariantCulture, out int s) ||
                    s >= position.Length || position[s] < 0) continue;
                var fields = records[index].Elements().ToArray();
                if (fields.Length <= position[s] || fields.Any(f => f.Name != rd + "v")) continue;
                if (int.TryParse(fields[position[s]].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int errorType))
                    errorTypes[vm] = errorType;
            }
        } catch (Exception ex) when (ex is XmlException or IOException or InvalidDataException or UriFormatException) { errorTypes.Clear(); }
    }

    static object WithFormulaSession(object reply, JsonNode session) {
        if (session == null) return reply;
        var node = JsonSerializer.SerializeToNode(reply, reply.GetType(), json).AsObject();
        node["formulaSession"] = session;
        return node;
    }
}

// The page's requests to its formula session: statsdirect_formula(id, request) in the bridge.
public static class FormulaIO {
    // The reply to one request, as UTF-8 JSON.
    public static ReadOnlySpan<byte> Execute(string id, ReadOnlySpan<byte> request) {
        var session = WorkbookIO.FormulaSessionFor(id);
        if (session == null) return "{\"error\":\"There is no formula session for this workbook.\",\"lost\":true}"u8;
        var reply = new ArrayBufferWriter<byte>(1 << 12);
        // One request at a time for a workbook; another workbook's session is not kept waiting.
        lock (session) {
            try { session.Handle(request, reply); }
            catch (Exception e) {
                // Anything the session did not expect leaves it in doubt: the page is told to stop using it.
                reply.Clear();
                using var writer = new Utf8JsonWriter(reply);
                writer.WriteStartObject();
                writer.WriteString("error", "The formula engine failed: " + e.Message);
                writer.WriteBoolean("lost", true);
                writer.WriteEndObject();
            }
        }
        return reply.WrittenSpan;
    }

    // The request is UTF-8 text ending in a zero byte, as is the reply, which Free releases.
    [UnmanagedCallersOnly]
    public static unsafe IntPtr Invoke(IntPtr id, IntPtr request) {
        try {
            var reply = Execute(Marshal.PtrToStringUTF8(id), MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)request));
            IntPtr memory = Marshal.AllocCoTaskMem(reply.Length + 1);
            reply.CopyTo(new Span<byte>((void*)memory, reply.Length));
            ((byte*)memory)[reply.Length] = 0;
            return memory;
        } catch (Exception e) {
            return Marshal.StringToCoTaskMemUTF8(JsonSerializer.Serialize(new { error = e.Message, lost = true }));
        }
    }
    [UnmanagedCallersOnly]
    public static void Free(IntPtr result) => Marshal.FreeCoTaskMem(result);
}
