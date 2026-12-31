using System;
using RoundTripNumber = StatsDirect.Formulas.RoundTripNumber;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Linq;
using ClosedXML.Excel;

// Host file I/O only. The vendored StatsDirect calculation layer is unchanged.
//
// Workbooks are read by streaming each worksheet part with XmlReader, so a sheet of Excel's
// full dimensions (1,048,576 rows by 16,384 columns) costs memory only for the cells it
// holds. The cells are delivered either as per-cell JSON (`cells`) or, when the request
// names a `snapshot` directory, as one typed columnar file per sheet (see Snapshot below)
// that the grid loads into typed arrays without going through JSON.
//
// Saving writes a new workbook with a streaming XML writer. An unchanged source workbook
// is copied with its original calculation settings and cached results. An edited, small
// workbook without formulas can use the ClosedXML patcher. Any edited workbook with
// formulas streams: preserving the formula expressions but clearing their saved results
// lets Excel calculate for the new inputs without sending a different engine's results to R.
public static partial class WorkbookIO {
    // Above this many cells (original plus edits) a patch streams instead of loading ClosedXML.
    public const int ClosedXmlCells = 1000000;
    const int MaxRows = 1048576, MaxCols = 16384;
    static readonly ConcurrentDictionary<string, (string path, long cells, bool hasFormulas, Dictionary<string, bool> locks, List<string> names, Dictionary<string,bool> filters, Dictionary<string, List<HiddenSpan>> hidden, FormulaInputs inputs, CalculationInfo calculation)> originals = new();
    static WorkbookIO() {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { foreach (var original in originals.Values) { try { File.Delete(original.path); } catch { } } };
    }
    static readonly JsonSerializerOptions json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, Converters = { new RoundTripNumber.Converter() } };
    // SavedEmpty marks empty saved text, including an array/spill or data-table result without its own formula element.
    // Number is the one beneath a date or a time, whose text is to the millisecond.
    public sealed record Cell(int Col, int Row, string Text, string Kind, string Formula = "",
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? SavedEmpty = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Percent = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Number = null);
    // Formula result regions are inclusive and zero-based. They stay separate from cell formula expressions, and from the
    // sparse snapshot cells, so a missing dependent needs no materialised cell to retain its formula origin.
    public sealed record FormulaRegion(int FirstRow, int LastRow, int FirstColumn, int LastColumn,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string ArrayKind = null) {
        internal bool RecalculatesChildren { get; init; }
    }
    public sealed record Sheet(string Name, int Rows, int Columns, bool Hidden, List<Cell> Cells, int Count, int FormulaCount, string Snapshot,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<FormulaRegion> FormulaRegions = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<HiddenSpan> HiddenSpans = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<FormulaRegion> MergedRegions = null,
        // Whether the workbook counts its dates from 1904 (true, or absent): what its numbers mean as dates, and which number a
        // date is that was typed as text.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Date1904 = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Locked = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? LockProtected = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Freeze Freeze = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<ColumnWidth> Widths = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ViewSettings Settings = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<CellStyle> Styles = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? StylesOmitted = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<CellNote> Comments = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PageSettings PageSetup = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SheetFilter AutoFilter = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? FilterBlocked = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? FilterRowsBlocked = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<FormulaRegion> HyperlinkCells = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? HyperlinkSortBlocked = null,
        // True even when there were no arrays. A reader predating this check cannot certify scalar formulas.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ArrayMetadata = null,
        // Shared, attributed and metadata-backed formulas can appear scalar after import.
        // The grid must have this inventory before offering any edits of imported formulas.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<int[]> ProtectedFormulaCells = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<int[]> PriorArrayErrors = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<int[]> PriorFormulaErrors = null,
        // Formula cells whose results disagreed with the file's values when a save in StatsDirect dropped those values.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<int[]> PriorDifferences = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FormatRuns NumberFormats = null);
    // Zero-based inclusive row/column intervals, in final sheet coordinates when saving.
    public sealed record HiddenSpan(bool Columns, int First, int Last);
    public sealed record Patch(string Name, List<Cell> Cells);
    public sealed record Request(string Action, string Path, string Id, List<Patch> Sheets, string Snapshot, bool Stream = false, List<SheetInserts> Inserts = null, string Password = null, bool? Existing = null, ChosenFile Chosen = null,
        JsonElement? GraphicalModels = null, Dictionary<string, GraphicalAnchor> GraphicalAnchors = null, List<WorksheetEdit> WorksheetEdits = null,
        List<SheetHolds> Holds = null, RegionSettings Region = null, string SeveralRates = null);
    // How the person at the computer writes dates, numbers and money (Sources/WorksheetRegion.swift, formulas): the text of a cell
    // is read by it where a formula wants a number, as in Excel. Without it, text that turns on the region is not calculated.
    public sealed record RegionSettings(string Order, bool MonthFirst, string Separator, string DecimalSeparator, string GroupingSeparator,
        string Currency, bool CurrencyBehind, List<string> Months);
    // The formula results that are on hold as a save begins (Grid/engine-calculation.mjs, holdsForSave), each cell as zero-based
    // [column, row] where it is now. Errors: the file had an error value there that the local calculation has not explained.
    // Results: the local result disagreed with the file's value when the workbook was opened. A save that drops the file's
    // values must carry both, or reopening would show these results as checked.
    // Arrays: the range that each dynamic array fills now, as [column, row, columns, rows].
    public sealed record SheetHolds(string Name, List<int[]> Errors = null, List<int[]> Results = null, List<int[]> Arrays = null);
    // What the app found at the name as its save panel closed (Sources/FileReplacement.swift, ChosenName.engineRequest).
    public sealed record ChosenFile(long Size, long Seconds, long Nanoseconds, string Sha256);
    // Columns inserted into an opened worksheet by the grid (a write-back placed before existing columns), in the
    // order they were made and in the coordinates of that moment; the cells sent to save are in the final coordinates.
    public sealed record SheetInserts(string Name, List<Insert> Inserts);
    public sealed record Insert(int Col, int Count);
    static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    static readonly XNamespace PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static string Execute(string input) => Answer(() => {
        var request = JsonSerializer.Deserialize<Request>(input, json) ?? throw new Exception("Missing workbook request.");
        return request.Action switch {
            "open" => Open(request.Path, request.Snapshot, request.Password, request.Region),
            "save" => Save(request),
            "exportXls" => ExportXls(request),
            "validateInserts" => ValidateInsertions(request),
            "close" => Close(request.Id),
            "session" => NewFormulaSession(request),
            _ => throw new Exception("Unknown workbook action.")
        };
    });
    static string Answer(Func<object> work) {
        try { return JsonSerializer.Serialize(work(), json); }
        catch (ExcelDataReader.Exceptions.InvalidPasswordException) {
            return JsonSerializer.Serialize(new { error = "This workbook needs its opening password.", code = "workbookPassword" }, json);
        } catch (Exception ex) { return JsonSerializer.Serialize(new { error = ex.Message }, json); }
    }

    static object Close(string id) {
        formulaSessions.TryRemove(id ?? "", out _);
        if (dataCopies.TryRemove(id ?? "", out _)) return new { ok = true };
        if (!originals.TryRemove(id ?? "", out var original)) return new { ok = false };
        try { File.Delete(original.path); } catch { }
        return new { ok = true };
    }

    // ---- Typed columnar snapshot -------------------------------------------------------
    // Little-endian. Header: "SCOL" u32, version u32 (1), sheet count u32, flags u32 (bit 0:
    // every column header has an extras count after its formula count, and an extras string
    // group of loader metadata follows its formulas; written when any cell has extras, skipped
    // when read here). Sheet: name length u32, UTF-8 name, pad to 4, column count u32. Column:
    // index u32, cell count n u32, text count u32, formula count u32, (extras count u32), rows
    // u32[n], kinds u8[n], pad to 8, numbers f64[n], then text, formula and extras entries
    // (cell ordinal u32, byte length u32, UTF-8), each group padded to 4. Kinds: 0 blank,
    // 1 number, 2 text, 3 datetime, 4 timespan, 5 boolean, 6 error. A number cell carries its
    // value; every other kind carries text. An extras entry is a JSON object: the loader writes
    // {"savedEmpty":true} for a formula whose saved result is empty text (the grid's col.extra).
    static readonly string[] KindNames = { "blank", "number", "text", "datetime", "timespan", "boolean", "error" };
    // A percentage remains a number everywhere. The local worksheet summary needs the
    // original display unit, without changing the value, saved style or analysis input.
    const string PercentExtra = "{\"percent\":true}";
    const string SavedEmptyExtra = "{\"savedEmpty\":true}";
    public sealed class ColumnData {
        public int Col;
        public readonly List<int> Rows = new();
        public readonly List<byte> Kinds = new();
        public readonly List<double> Nums = new();
        public readonly List<KeyValuePair<int, string>> Texts = new();
        public readonly List<KeyValuePair<int, string>> Formulas = new();
        // Only populated by ValidateFormulaEdits, never by the workbook reader.
        internal Dictionary<int, string> Authored;
        internal HashSet<int> Dynamic, Kept;
        internal int DynamicMetadata;
        internal StatsDirect.Formulas.FormulaEntry FormulaEntry;
        internal string AuthoredAt(int i) => Authored?.GetValueOrDefault(i);
        internal bool HasOutput(int i) => Kinds[i] != 0 || AuthoredAt(i)?.Length > 0;
        public readonly List<KeyValuePair<int, string>> Extras = new();
        // The number that the file has for a date or a time (kinds 3 and 4), whose text is only to the millisecond. NaN where there is
        // none: a date typed as text, an ISO date, or one that Excel cannot hold.
        internal bool HasSerial(int i) => Kinds[i] is 3 or 4 && double.IsFinite(Nums[i]);
        public void Add(int row, byte kind, double num, string text, string formula, string extra = "") {
            int ordinal = Rows.Count;
            Rows.Add(row); Kinds.Add(kind); Nums.Add(num);
            if (kind != 1 && text.Length > 0) Texts.Add(new(ordinal, text));
            if (formula.Length > 0) Formulas.Add(new(ordinal, formula));
            if (extra.Length > 0) Extras.Add(new(ordinal, extra));
        }
        public string TextAt(int i) => Kinds[i] == 1 ? JsNumber(Nums[i]) : Texts.Count > 0 && Texts.BinarySearch(new(i, null), OrdinalOrder) is int k && k >= 0 ? Texts[k].Value : "";
        static readonly Comparer<KeyValuePair<int, string>> OrdinalOrder = Comparer<KeyValuePair<int, string>>.Create((a, b) => a.Key.CompareTo(b.Key));
    }
    public sealed class SheetData {
        internal bool SpellFormulas, HasRates;
        internal Dictionary<string, MasterFormula> ForeignMasters;
        public string Name;
        public readonly SortedDictionary<int, ColumnData> Columns = new();
        public readonly List<FormulaRegion> FormulaRegions = new();
        public readonly List<int[]> ProtectedFormulaCells = new();
        public readonly List<int[]> PriorArrayErrors = new();
        public readonly List<int[]> PriorFormulaErrors = new();
        public readonly List<int[]> PriorDifferences = new();
        // The same zero-based rectangle shape, kept separate from formula and value data.
        public readonly List<FormulaRegion> MergedRegions = new();
        public readonly List<FormulaRegion> HyperlinkCells = new();
        public bool HyperlinkSortBlocked;
        // The ranges that dynamic arrays fill, by the row and column of their formulas (ArrayRanges).
        public Dictionary<(int row, int col), (int rows, int cols)> ArrayRanges;
        public readonly List<HiddenSpan> HiddenSpans = new();
        public bool Locked, LockProtected, StylesOmitted;
        internal FormatRuns NumberFormats;
        public bool FilterBlocked, FilterRowsBlocked, FilterMode, TableParts;
        internal readonly List<string> TableIds = new();
        // For the formula engine only: cells whose error Excel recorded as a rich value, with its error type.
        internal List<(int Row, int Col, int ErrorType)> RichErrors;
        internal bool FilterCriterion;
        public SheetFilter AutoFilter;
        public Freeze Freeze;
        public ViewSettings Settings;
        public PageSettings PageSetup = PageSettings.Defaults;
        public readonly List<ColumnWidth> Widths = new();
        public readonly List<CellStyle> Styles = new();
        public void Hide(bool columns, int first, int last) {
            if (HiddenSpans.Count > 0 && HiddenSpans[^1] is var span && span.Columns == columns &&
                first >= span.First && first <= span.Last + 1) {
                HiddenSpans[^1] = span with { Last = Math.Max(span.Last, last) };
            } else HiddenSpans.Add(new HiddenSpan(columns, first, last));
        }
        public ColumnData Column(int c) { if (!Columns.TryGetValue(c, out var d)) Columns[c] = d = new ColumnData { Col = c }; return d; }
    }
    static void Pad(BinaryWriter w, int align) { while (w.BaseStream.Position % align != 0) w.Write((byte)0); }
    public static void WriteSnapshot(Stream stream, IReadOnlyList<SheetData> sheets) {
        using var w = new BinaryWriter(stream, Encoding.UTF8, true);
        bool extras = sheets.Any(s => s.Columns.Values.Any(c => c.Extras.Count > 0));
        w.Write(0x4C4F4353u); w.Write(1u); w.Write((uint)sheets.Count); w.Write(extras ? 1u : 0u);
        foreach (var sheet in sheets) {
            var name = Encoding.UTF8.GetBytes(sheet.Name ?? ""); w.Write((uint)name.Length); w.Write(name); Pad(w, 4);
            w.Write((uint)sheet.Columns.Count);
            foreach (var col in sheet.Columns.Values) {
                int n = col.Rows.Count;
                w.Write((uint)col.Col); w.Write((uint)n); w.Write((uint)col.Texts.Count); w.Write((uint)col.Formulas.Count);
                if (extras) w.Write((uint)col.Extras.Count);
                foreach (var r in col.Rows) w.Write((uint)r);
                w.Write(col.Kinds.ToArray()); Pad(w, 8);
                foreach (var x in col.Nums) w.Write(x);
                foreach (var group in extras ? new[] { col.Texts, col.Formulas, col.Extras } : new[] { col.Texts, col.Formulas }) {
                    foreach (var (ordinal, text) in group) { var bytes = Encoding.UTF8.GetBytes(text); w.Write((uint)ordinal); w.Write((uint)bytes.Length); w.Write(bytes); }
                    Pad(w, 4);
                }
            }
        }
    }
    static readonly UTF8Encoding FormulaEncoding = new(false, true);
    public static List<SheetData> ReadSnapshot(Stream stream) {
        using var r = new BinaryReader(stream, Encoding.UTF8, true);
        if (r.ReadUInt32() != 0x4C4F4353u || r.ReadUInt32() != 1u) throw new Exception("The worksheet snapshot is not in a recognised format.");
        int sheetCount = (int)r.ReadUInt32(); uint flags = r.ReadUInt32();
        void Align(int a) { while (r.BaseStream.Position % a != 0) r.ReadByte(); }
        var sheets = new List<SheetData>();
        for (int s = 0; s < sheetCount; s++) {
            var sheet = new SheetData { Name = Encoding.UTF8.GetString(r.ReadBytes((int)r.ReadUInt32())) }; Align(4);
            int columns = (int)r.ReadUInt32();
            for (int c = 0; c < columns; c++) {
                var col = new ColumnData { Col = (int)r.ReadUInt32() };
                int n = (int)r.ReadUInt32(), texts = (int)r.ReadUInt32(), formulas = (int)r.ReadUInt32();
                int extras = (flags & 1) != 0 ? (int)r.ReadUInt32() : 0;
                for (int i = 0; i < n; i++) col.Rows.Add((int)r.ReadUInt32());
                col.Kinds.AddRange(r.ReadBytes(n)); Align(8);
                for (int i = 0; i < n; i++) col.Nums.Add(r.ReadDouble());
                for (int i = 0; i < texts; i++) { int o = (int)r.ReadUInt32(); col.Texts.Add(new(o, Encoding.UTF8.GetString(r.ReadBytes((int)r.ReadUInt32())))); }
                Align(4);
                for (int i = 0; i < formulas; i++) {
                    int o = (int)r.ReadUInt32(), length = (int)r.ReadUInt32();
                    if (length <= 0 || length > 8192 * 4) throw new InvalidDataException("Invalid size for a worksheet formula.");
                    var bytes = r.ReadBytes(length);
                    if (bytes.Length != length) throw new EndOfStreamException("An edited formula was incomplete.");
                    col.Formulas.Add(new(o, FormulaEncoding.GetString(bytes)));
                }
                Align(4);
                // Loader metadata (the R data markers) has no meaning in a workbook.
                for (int i = 0; i < extras; i++) { r.ReadUInt32(); r.ReadBytes((int)r.ReadUInt32()); }
                if (extras > 0) Align(4);
                if (!sheet.Columns.TryAdd(col.Col, col)) throw new Exception("Duplicate column in worksheet snapshot.");
            }
            sheets.Add(sheet);
        }
        return sheets;
    }
    static IEnumerable<Cell> Cells(SheetData sheet) {
        foreach (var col in sheet.Columns.Values) {
            var formulas = col.Formulas.ToDictionary(p => p.Key, p => p.Value);
            var extras = col.Extras.ToDictionary(p => p.Key, p => p.Value);
            for (int i = 0; i < col.Rows.Count; i++) {
                extras.TryGetValue(i, out var extra);
                yield return new Cell(col.Col, col.Rows[i], col.TextAt(i), KindNames[col.Kinds[i]], formulas.TryGetValue(i, out var f) ? f : "",
                    extra == SavedEmptyExtra ? true : null, extra == PercentExtra ? true : null, col.HasSerial(i) ? col.Nums[i] : null);
            }
        }
    }
    static SheetData FromCells(string name, IEnumerable<Cell> cells) {
        var sheet = new SheetData { Name = name };
        foreach (var cell in cells) {
            if (!string.IsNullOrEmpty(cell.Formula) && cell.Formula != "=~C~" && (cell.Kind != "blank" || !string.IsNullOrEmpty(cell.Text)))
                throw new Exception($"{name}: a formula could not be saved. Undo the last change, then save.");
            if (cell.Formula == "=~C~" && (!KindNames.Contains(cell.Kind) || cell.Kind == "blank" && !string.IsNullOrEmpty(cell.Text)))
                throw new InvalidDataException("Invalid replacement for a cleared formula.");
            byte kind = (byte)Math.Max(0, Array.IndexOf(KindNames, cell.Kind ?? "text"));
            var text = cell.Text ?? "";
            if (text.Length == 0) kind = 0;
            double num = double.NaN;
            if (kind == 1 && !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out num)) throw new Exception($"'{text}' is not a number.");
            if (kind is 3 or 4 && cell.Number is double number) num = number;
            sheet.Column(cell.Col).Add(cell.Row, kind, num, text, cell.Formula ?? "");
        }
        return sheet;
    }

    // JavaScript's Number-to-string form, so the grid stores the value as a double without
    // keeping the file's own spelling. Start with digits that round-trip.
    public static string JsNumber(double v) {
        if (double.IsNaN(v)) return "NaN";
        if (double.IsInfinity(v)) return v > 0 ? "Infinity" : "-Infinity";
        if (v == 0) return "0";
        var r = RoundTripNumber.Text(v);
        bool negative = r[0] == '-'; if (negative) r = r.Substring(1);
        int e = r.IndexOf('E'); int exp = 0;
        if (e >= 0) { exp = int.Parse(r.Substring(e + 1), CultureInfo.InvariantCulture); r = r.Substring(0, e); }
        int point = r.IndexOf('.'); string digits = point < 0 ? r : r.Remove(point, 1);
        int intDigits = point < 0 ? r.Length : point;
        int lead = 0; while (lead < digits.Length - 1 && digits[lead] == '0') { lead++; intDigits--; }
        digits = digits.Substring(lead).TrimEnd('0'); if (digits.Length == 0) digits = "0";
        int k = digits.Length, n = intDigits + exp;
        string body;
        if (k <= n && n <= 21) body = digits + new string('0', n - k);
        else if (0 < n && n <= 21) body = digits.Substring(0, n) + "." + digits.Substring(n);
        else if (-6 < n && n <= 0) body = "0." + new string('0', -n) + digits;
        else { int ex = n - 1; body = (k == 1 ? digits : digits.Substring(0, 1) + "." + digits.Substring(1)) + "e" + (ex < 0 ? "-" : "+") + Math.Abs(ex).ToString(CultureInfo.InvariantCulture); }
        return negative ? "-" + body : body;
    }

    // Metadata edits normally leave calculated values intact. Include defined names in the scan, so
    // e.g. a cell which uses a named SUBTOTAL cannot keep its old result when the filter changes.
    sealed class FormulaInputs {
        static readonly Regex functions = new(@"\b(SUBTOTAL|AGGREGATE|INDIRECT|SHEETS?|CELL|FORMULATEXT)\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        public bool HiddenRows { get; private set; }
        public bool Tabs { get; private set; }
        public bool Format { get; private set; }
        public void Include(string expression) {
            if (string.IsNullOrEmpty(expression) || HiddenRows && Tabs && Format) return;
            if (expression.Contains('"')) expression = Regex.Replace(expression, @"""[^""]*""", " ");
            foreach (Match call in functions.Matches(expression)) {
                switch (call.Groups[1].Value.ToUpperInvariant()) {
                    case "SUBTOTAL": case "AGGREGATE": HiddenRows = true; break;
                    case "CELL": Format = Tabs = true; break;
                    default: Tabs = true; break;
                }
            }
        }
    }

    // The calculation worker gets plain descriptions of local ranges. It never opens a
    // package, follows a relationship, evaluates a name during import or writes a workbook.
    // A missing local name could silently fall through to a global name with the same
    // spelling. Mark incomplete metadata so that the worker can withhold those results.
    sealed record CalculationName(string Name, string Formula, string Sheet);
    sealed record CalculationColumn(string Name);
    sealed record CalculationTable(string Sheet, string Name, string Range, List<CalculationColumn> Columns,
        bool TotalsRow, bool HeaderRow);
    sealed class CalculationInfo {
        public bool SpellNames, HasRates;
        // The names of the workbook and of its tables, which a formula may use as they are.
        public readonly HashSet<string> DefinedNames = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Dictionary<string, MasterFormula>> SpellSheets = new(StringComparer.OrdinalIgnoreCase);
        public string Mode { get; private set; } = "auto";
        public List<CalculationTable> Tables { get; } = new();
        public List<string> ActiveFilters { get; } = new();
        // Something in the workbook that could change a result was not read. No formula is then calculated or entered here.
        public bool Incomplete { get; private set; }
        // Every name of the workbook goes to the formula session, whatever it stands for (a LAMBDA, a range that grows with
        // the data): its reader judges each where a formula uses it. The page is told of them in the session's opening
        // reply, and the writer reads typed formulas by them (ValidateFormulaEdits).
        [JsonIgnore] public List<CalculationName> Names { get; } = new();
        static bool Flag(XElement e, string key) => (string)e.Attribute(key) is "1" or "true" or "on";

        // Before Workbook, which spells the names with them.
        public void TableNames(ZipArchive zip, List<SheetInfo> worksheets) {
            foreach (var part in worksheets.SelectMany(s => PartRelations(zip, s.Entry)).Where(r => r.type.EndsWith("/table", StringComparison.OrdinalIgnoreCase)).Select(r => r.part)) {
                if (Entry(zip, part) is not { } entry) continue;
                using var stream = entry.Open();
                using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                // A part that cannot be read is told of where the table itself is (Sheet).
                try { if (reader.MoveToContent() == XmlNodeType.Element && reader.GetAttribute("displayName") is string known) DefinedNames.Add(known); }
                catch (XmlException) { }
            }
        }

        public void Workbook(XElement book, List<SheetInfo> worksheets) {
            foreach (var d in book.Elements(S+"definedNames").Elements(S+"definedName")) if ((string)d.Attribute("name") is string known) DefinedNames.Add(known);
            SpellNames = book.Elements(S+"definedNames").Elements(S+"definedName").Any(d => d.Value != FileSpelling(d.Value, out _, DefinedNames));
            var calc = book.Element(S+"calcPr");
            Mode = (string)calc?.Attribute("calcMode") ?? "auto";
            if (calc != null && (Flag(calc,"iterate") || (string)calc.Attribute("refMode") == "R1C1" ||
                (string)calc.Attribute("fullPrecision") is "0" or "false" or "off")) Incomplete = true;
            // localSheetId counts non-worksheet tabs too.
            var tabs = book.Elements(S+"sheets").Elements(S+"sheet").Select(x => (string)x.Attribute("name")).ToList();
            var valid = worksheets.Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in book.Elements(S+"definedNames").Elements(S+"definedName")) {
                string name = (string)item.Attribute("name") ?? "";
                if (GraphHidden(item) && GraphAnchorName(name)) continue;
                // Excel's own names (_xlnm.Print_Area and its kin) go to the formula session without their mark, so
                // that a formula which uses one reads it. Nothing about one that cannot be taken keeps the workbook
                // from being calculated.
                bool excels = name.StartsWith("_xlnm.", StringComparison.OrdinalIgnoreCase);
                if (excels) name = name["_xlnm.".Length..];
                if (Names.Count >= 4096) { Incomplete = true; break; }
                string scope = null;
                if ((string)item.Attribute("localSheetId") is string index) {
                    if (!int.TryParse(index, NumberStyles.None, CultureInfo.InvariantCulture, out int i) ||
                        i >= tabs.Count || !valid.Contains(tabs[i])) { if (!excels) Incomplete = true; continue; }
                    scope = tabs[i];
                }
                string formula = item.Value.Trim();
                if (name.Length is 0 or > 255 || formula.Length is 0 or > 8192 ||
                    !seen.Add(scope+(excels ? "\0_xlnm." : "\0")+name) || Flag(item,"function") || Flag(item,"vbProcedure") ||
                    Flag(item,"xlm")) { if (!excels) Incomplete = true; continue; }
                Names.Add(new(name, formula, scope));
                HasRates |= formula.Contains("IRR", StringComparison.OrdinalIgnoreCase);
            }
        }
        public void Sheet(ZipArchive zip, SheetInfo sheet, SheetData data) {
            if (data.SpellFormulas) SpellSheets.Add(sheet.Entry, data.ForeignMasters);
            HasRates |= data.HasRates;
            // The edit guard also blocks foreign filters containing only a sort state.
            // Sorting alone does not turn a manually hidden row into a filtered row.
            if (data.FilterMode || data.FilterCriterion || data.AutoFilter != null) ActiveFilters.Add(sheet.Name);
            if (!data.TableParts) return;
            var links = PartLinks(zip, sheet.Entry).Where(l => l.type.EndsWith("/table",StringComparison.OrdinalIgnoreCase)).ToList();
            var ids = data.TableIds.ToHashSet(StringComparer.Ordinal);
            if (ids.Count == 0 || ids.Contains(null) || links.Count != ids.Count || ids.Count != data.TableIds.Count) {
                Incomplete = true;
                return;
            }
            foreach (var (id,_,part) in links) {
                var entry = Entry(zip,part);
                if (!ids.Remove(id) || entry == null || entry.Length > 4 * 1024 * 1024 || Tables.Count >= 1024) {
                    Incomplete = true;
                    return;
                }
                XElement table;
                try {
                    using var stream = entry.Open();
                    using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    table = XElement.Load(reader);
                } catch (XmlException) { Incomplete = true; continue; }
                var range = (string)table.Attribute("ref");
                var region = FormulaResultRegion(range);
                var name = (string)table.Attribute("displayName");
                var header = (string)table.Attribute("headerRowCount") ?? "1";
                var totals = (string)table.Attribute("totalsRowCount") ?? "0";
                var columns = table.Elements(S+"tableColumns").Elements(S+"tableColumn")
                    .Select(e => new CalculationColumn(Unescape((string)e.Attribute("name") ?? ""))).ToList();
                if (table.Name != S+"table" || (string)table.Attribute("tableType") is not (null or "worksheet") ||
                    string.IsNullOrEmpty(name) || name.Length > 255 || region == null ||
                    header is not ("0" or "1") || totals is not ("0" or "1") ||
                    columns.Count != region.LastColumn - region.FirstColumn + 1 ||
                    columns.Any(c => c.Name.Length is 0 or > 255) ||
                    columns.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != columns.Count ||
                    Tables.Any(t => StringComparer.OrdinalIgnoreCase.Equals(t.Name,name))) { Incomplete = true; continue; }
                Tables.Add(new CalculationTable(sheet.Name,name,range.Replace("$",""),columns,totals=="1",header=="1"));
            }
        }
    }

    // ---- Open ------------------------------------------------------------------------
    // A data copy (dataCopy) is any other transitional SpreadsheetML package, such as .xlsm, .xltx or .xltm: its values are read
    // exactly as an .xlsx's are, but, as with the compatibility reader (WorkbookImport.cs), only the values are kept (a formula's
    // saved result, without the formula) and the original is never patched.
    static object OpenXlsx(string path, string snapshotDir, bool dataCopy = false, RegionSettings region = null) {
        var id = Guid.NewGuid().ToString("N");
        var sheets = new List<Sheet>();
        var written = new List<string>();
        bool madeFolder = false;
        try {
        // The original is kept as a private copy so later edits on disk do not change what is patched. The copy is taken
        // first and the cells are read from it, so the grid and the copy hold the same workbook even when the file is
        // replaced while it is read (by a sync client, or Excel's AutoSave).
        string copy = null, importNotice = null, savedNotice = null;
        if (!dataCopy) {
            if (snapshotDir != null && !Directory.Exists(snapshotDir)) { Directory.CreateDirectory(snapshotDir); madeFolder = true; }
            copy = System.IO.Path.Combine(snapshotDir ?? System.IO.Path.GetTempPath(), $"statsdirect-workbook-{id}.xlsx");
            written.Add(copy);
            CopyContents(path, copy);
            (importNotice, savedNotice) = MendTableNames(copy);
        }
        GraphicalAttachment attachment = null;
        bool structureProtected;
        var formulaInputs = new FormulaInputs();
        var calculation = new CalculationInfo();
        // The formula engine (WorkbookFormulaSession.cs): the cells as they were read, for a session of the engine.
        var engineSheets = formulaEngine && !dataCopy ? new List<SheetData>() : null;
        bool date1904 = false;
        using (var zip = ZipFile.OpenRead(copy ?? path)) {
            var package = new Package(zip, inputs: dataCopy ? null : formulaInputs, calculation: dataCopy ? null : calculation);
            structureProtected = package.StructureProtected;
            date1904 = package.Date1904;
            if (!dataCopy) attachment = ReadGraphicalModels(zip, package);
            int index = 0;
            foreach (var info in package.Sheets) {
                var data = new SheetData { Name = info.Name };
                int count = 0, formulas = 0, rows = 0, cols = 0;
                ReadSheet(zip, package, info, data, ref count, ref formulas, ref rows, ref cols, dataCopy);
                if (data.TableParts && TableFiltersActive(zip,info.Entry)) data.FilterCriterion = data.FilterRowsBlocked = true;
                if (data.FilterMode && data.AutoFilter == null) data.FilterBlocked = data.FilterRowsBlocked = true;
                if (!dataCopy) calculation.Sheet(zip,info,data);
                if (!dataCopy) foreach (var column in data.Columns.Values)
                    foreach (var cell in column.Formulas) formulaInputs.Include(cell.Value);
                engineSheets?.Add(data);
                string snapshot = null; List<Cell> cells;
                if (snapshotDir != null) {
                    Directory.CreateDirectory(snapshotDir);
                    snapshot = System.IO.Path.Combine(snapshotDir, $"{id}-{index}.sdcol");
                    written.Add(snapshot);
                    using var stream = File.Create(snapshot);
                    WriteSnapshot(stream, new[] { data });
                    cells = new List<Cell>();
                } else cells = Cells(data).ToList();
                sheets.Add(new Sheet(info.Name, rows, cols, info.Hidden, cells, count, formulas, snapshot,
                    data.FormulaRegions.Count == 0 ? null : data.FormulaRegions,
                    data.HiddenSpans.Count == 0 ? null : data.HiddenSpans,
                    data.MergedRegions.Count == 0 ? null : data.MergedRegions, package.Date1904 ? true : null,
                    data.Locked ? true : null, data.LockProtected ? true : null,
                    data.Freeze, data.Widths.Count == 0 ? null : data.Widths, data.Settings ?? (dataCopy ? null : package.Defaults),
                    data.Styles.Count == 0 ? null : data.Styles, data.StylesOmitted ? true : null,
                    dataCopy ? null : ReadNotes(zip, info.Entry), dataCopy ? null : data.PageSetup,
                    data.FilterBlocked ? null : data.AutoFilter, data.FilterBlocked ? true : null,
                    data.FilterBlocked ? data.FilterRowsBlocked : null,
                    data.HyperlinkCells.Count == 0 ? null : data.HyperlinkCells, data.HyperlinkSortBlocked ? true : null,
                    ArrayMetadata: dataCopy ? null : true, ProtectedFormulaCells: dataCopy ? null : data.ProtectedFormulaCells,
                    PriorArrayErrors: dataCopy || data.PriorArrayErrors.Count == 0 ? null : data.PriorArrayErrors,
                    PriorFormulaErrors: dataCopy || data.PriorFormulaErrors.Count == 0 ? null : data.PriorFormulaErrors,
                    PriorDifferences: dataCopy || data.PriorDifferences.Count == 0 ? null : data.PriorDifferences,
                    NumberFormats: dataCopy ? null : data.NumberFormats));
                index++;
            }
        }
        if (sheets.Count == 0) throw new Exception("The workbook contains no worksheets.");
        if (dataCopy) {
            dataCopies[id] = System.IO.Path.GetFullPath(path);
            return new { id, name = System.IO.Path.GetFileName(path), sheets, formulaCount = 0,
                cellCount = sheets.Sum(s => (long)s.Count), dataCopy = true, importNotice = DataCopyNotice };
        }
        originals[id] = (copy, sheets.Sum(x => (long)x.Count), sheets.Any(x => x.FormulaCount > 0),
            sheets.Where(s => s.Locked == true).ToDictionary(s => s.Name, s => s.LockProtected == true, StringComparer.OrdinalIgnoreCase),
            sheets.Select(s => s.Name).ToList(),
            sheets.Where(s => s.FilterBlocked == true || s.AutoFilter != null).ToDictionary(s => s.Name, s => s.FilterBlocked == true),
            sheets.ToDictionary(s => s.Name, s => s.HiddenSpans ?? new(), StringComparer.OrdinalIgnoreCase), formulaInputs, calculation);
        var result = new { id, name = System.IO.Path.GetFileName(path), sheets, structureProtected, formulaInputs, calculation, formulaCount = sheets.Sum(s => s.FormulaCount), cellCount = sheets.Sum(s => s.Count), importNotice, savedNotice };
        var formulaSession = engineSheets == null ? null : OpenFormulaSession(id, engineSheets, calculation, date1904, region);
        if (attachment == null) return WithFormulaSession(result, formulaSession);
        if (attachment.Warning != null)
            return WithFormulaSession(new { id, result.name, sheets, structureProtected, formulaInputs, calculation, result.formulaCount, result.cellCount, importNotice, savedNotice, graphicalModelsWarning = attachment.Warning }, formulaSession);
        return WithFormulaSession(new { id, result.name, sheets, structureProtected, formulaInputs, calculation, result.formulaCount, result.cellCount, importNotice, savedNotice,
            graphicalModels = attachment.Models, graphicalAnchors = attachment.Anchors }, formulaSession);
        } catch {
            foreach (var file in written) { try { File.Delete(file); } catch { } }
            if (madeFolder) { try { Directory.Delete(snapshotDir); } catch { } }   // only while it is empty
            throw;
        }
    }
    // A new file holding the source's bytes, which those who may read or write the source may read or write, and its
    // owner always. A file-system copy would also give it the source's modification time, a read-only permission and
    // Finder lock, and a locked copy can be neither patched nor removed.
    static void CopyContents(string source, string target) {
        using var input = File.OpenRead(source);
        using var output = OperatingSystem.IsWindows() ? File.Create(target)
            : new FileStream(target, new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, UnixCreateMode = WorkbookPermissions(File.GetUnixFileMode(input.SafeFileHandle)) });
        input.CopyTo(output);
    }
    // The owner's access is restored when saving a read-only source under another name.
    static UnixFileMode WorkbookPermissions(UnixFileMode mode) =>
        mode & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite)
        | UnixFileMode.UserRead | UnixFileMode.UserWrite;

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    static void SetSavedWorkbookPermissions(string stagedFile, string opened, string destination) {
        var mode = opened == null ? File.GetUnixFileMode(stagedFile) : WorkbookPermissions(File.GetUnixFileMode(opened));
        // Replacing a file must also respect the destination's restrictions. Only absence means there is no mode to keep.
        try { mode &= File.GetUnixFileMode(destination); } catch (FileNotFoundException) { }
        File.SetUnixFileMode(stagedFile, mode);
    }
    // Saving keeps who can read the file (reliability audit R5), as the app's other data files do (Sources/FileReplacement.swift).
    // The workbook, written behind the owner-only staging folder, is given the more restrictive of its own mode and the old
    // file's, the old file's access-control list (the entries it inherited included, still marked inherited) and its group when
    // that group's mode bits grant anything. A new workbook is given what a file created in its folder inherits, worked out from
    // the folder's own list, and its move never replaces a file that appeared meanwhile; nothing is created at the destination
    // first. An entry denying deletion would stop the move and one denying changes to the list would stop it being completed, so
    // both are added once the file is in place; every entry about reading or writing is on it before. When the access cannot be
    // given or the move is not allowed (a file whose list denies deleting it cannot be replaced), nothing is replaced, and the
    // list given to the staged copy is removed so that the copy can be deleted.
    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    static void InstallWorkbook(string staged, string opened, string destination, ChosenName chosen) {
        // Serialize the check, rename and final ACL with every Mac copy, including Swift exports.
        // A free name is already protected by exclusive create.
        using var folderLock = chosen.Taken ? LockSaveFolder(destination) : null;
        var mode = opened == null ? File.GetUnixFileMode(staged) : WorkbookPermissions(File.GetUnixFileMode(opened));
        bool replacing = true;
        try { mode &= File.GetUnixFileMode(destination); } catch (FileNotFoundException) { replacing = false; }
        if (replacing && !chosen.Taken) throw Appeared(destination);
        IntPtr acl = IntPtr.Zero, early = IntPtr.Zero;
        bool copyList = true;
        try {
            acl = RequiredRules(destination, replacing);
            // Denying deletion would stop the move and denying changes to the list would stop it being completed: those two rights
            // are left out of every deny entry until the workbook is in place. Everything else, reading and writing included, is on
            // it before the move, also when one entry denies reading and deletion together.
            if (acl != IntPtr.Zero) early = Entries(acl, e => !OnlyBlocksMove(e), WithoutMoveRights, destination);
            try {
                if (replacing) {
                    uint group = GroupOf(destination);
                    const UnixFileMode groupBits = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute;
                    if (group != GroupOf(staged) && chown(staged, uint.MaxValue, group) != 0 && (mode & groupBits) != 0) throw AccessNotKept(destination);
                }
                // On a shared drive that lets you change files but not who may open them, the new version cannot be given the file's
                // mode or list. The save goes on where nothing needs copying, as on Windows 5.4.8 (DocumentWrite.Exchange): a new
                // workbook takes what its folder gives it, and one with no rules of its own is replaced by one with its folder's. A
                // workbook with rules of its own is not saved over: the message says why, and to use Save As.
                if (File.GetUnixFileMode(staged) != mode) {
                    int error = SetMode(staged, mode);
                    if (error != 0 && !ByDrive(error)) throw AccessNotKept(destination);
                    if (error != 0 && replacing) throw RulesLost(destination);
                }
                if (early != IntPtr.Zero) {
                    int error = SetList(staged, early);
                    if (error != 0 && !ByDrive(error)) throw AccessNotKept(destination);
                    copyList = error == 0;
                }
                // Inheritance through a staging directory can differ from inheritance beside it.
                // Check the actual file, including the case where it gained unexpected entries.
                if (!copyList || early == IntPtr.Zero) {
                    if (SameRules(staged, acl, destination)) copyList = false;
                    else if (!copyList || acl == IntPtr.Zero) throw RulesLost(destination, replacing);
                }
                if (replacing) { chosen.Confirm(destination); if (rename(staged, destination) != 0) throw NotAllowed(destination); }
                else {
                    TestPause("placing");
                    if (renamex_np(staged, destination, RenameExclusive) != 0) {
                        int error = Marshal.GetLastPInvokeError();
                        if (error == FileExists) throw Appeared(destination);
                        if (error != OperationNotSupported && error != InvalidArgument) throw NotAllowed(destination);
                        CopyToNewFile(staged, destination, mode, copyList ? early : IntPtr.Zero, copyList ? acl : IntPtr.Zero);
                        return;
                    }
                }
            } catch { ClearAccessList(staged); throw; }
            if (copyList && acl != IntPtr.Zero && SetList(destination, acl) != 0) {
                // Only a new workbook, which StatsDirect has just made, can be taken back.
                if (!replacing) { File.Delete(destination); throw AccessNotKept(destination); }
                throw new IOException($"{Path.GetFileName(destination)} was saved, but not every entry of its access settings could be restored. Check its access settings in the Finder's Get Info window.");
            }
        } finally {
            if (acl != IntPtr.Zero) acl_free(acl);
            if (early != IntPtr.Zero) acl_free(early);
        }
    }
    // The folder's lock, which the app's saves take too (FileReplacement.install and folderLock): the folder itself, opened for
    // search (O_SEARCH | O_CLOEXEC), which stays the same folder across the replacement; or, on a drive that cannot lock a folder
    // (an SMB share answers EISDIR), a file on this Mac named for the folder, as folderLock names it. Another save is waited for
    // up to five seconds, as the app waits.
    static Microsoft.Win32.SafeHandles.SafeFileHandle LockSaveFolder(string destination) {
        const int search = 0x40100000, closeOnExec = 0x01000000, readWrite = 2, noFollow = 0x100;
        const int shared = 1, exclusive = 2, nonBlocking = 4, unlock = 8, interrupted = 4, wouldBlock = 35;
        string folder = Path.GetDirectoryName(destination);
        Microsoft.Win32.SafeHandles.SafeFileHandle handle = null;
        if (Environment.GetEnvironmentVariable("STATSDIRECT_TEST_NO_FOLDER_LOCKS") != "1") {
            int fd = open(folder, search | closeOnExec);
            if (fd < 0) throw LockUnavailable();
            handle = new Microsoft.Win32.SafeHandles.SafeFileHandle((IntPtr)fd, ownsHandle: true);
            if (flock(handle, shared | nonBlocking) == 0) flock(handle, unlock);
            else if (Marshal.GetLastPInvokeError() is not (wouldBlock or interrupted)) { handle.Dispose(); handle = null; }
        }
        if (handle == null) {
            var info = new byte[256];
            if (stat(folder, info) != 0) throw LockUnavailable();
            // A second launch can have a different TMPDIR. Use the same per-user name as FileReplacement.folderLock.
            uint user = geteuid();
            string path = FormattableString.Invariant($"/private/tmp/StatsDirect-folder-{user}-{BitConverter.ToInt32(info, 0)}-{BitConverter.ToUInt64(info, 8)}.lock");
            // Made here by .NET, which gives it a mode: open with O_CREAT takes its mode as a variadic argument, which a binding
            // cannot pass on Apple silicon. An existing file is kept.
            try {
                using var created = new FileStream(path, new FileStreamOptions {
                    Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.ReadWrite | FileShare.Delete,
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            const int nonBlockingOpen = 4;
            int fd = open(path, readWrite | closeOnExec | noFollow | nonBlockingOpen);
            if (fd < 0) throw LockUnavailable();
            handle = new Microsoft.Win32.SafeHandles.SafeFileHandle((IntPtr)fd, ownsHandle: true);
            // Darwin stat: st_uid 16, st_nlink 6, st_mode 4. Require a private regular file with one link.
            if (fstat(fd, info) != 0 || BitConverter.ToUInt32(info, 16) != user || BitConverter.ToUInt16(info, 6) != 1
                || (BitConverter.ToUInt16(info, 4) & 0xF03F) != 0x8000) {
                handle.Dispose();
                throw LockUnavailable();
            }
        }
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (flock(handle, exclusive | nonBlocking) != 0) {
            int error = Marshal.GetLastPInvokeError();
            if (error != wouldBlock && error != interrupted) { handle.Dispose(); throw LockUnavailable(); }
            if (DateTime.UtcNow >= deadline) { handle.Dispose(); throw LockBusy(); }
            System.Threading.Thread.Sleep(20);
        }
        return handle;
    }
    static IOException LockBusy() => new("Another save in the same folder has not finished, so nothing was replaced. Try again in a moment.");
    static IOException LockUnavailable() => new("StatsDirect could not lock the folder it saves in, so nothing there was replaced.");
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport("libSystem.B.dylib")]
    static extern uint geteuid();
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int flock(Microsoft.Win32.SafeHandles.SafeFileHandle fd, int operation);

    const int ExtendedAcl = 0x100, NoEntry = 2, OperationNotSupported = 45, ExtendedDeny = 2;
    const int InheritedEntry = 1 << 4, FileInherit = 1 << 5, DirectoryInherit = 1 << 6, LimitInherit = 1 << 7, OnlyInherit = 1 << 8;
    const int NoInherit = 1 << 17, NotPermitted = 1, AccessDenied = 13;
    // Tests only (Tests/test_excel_edges.py): STATSDIRECT_TEST_FIXED_PERMISSIONS=1 refuses every change of a mode or an access list, as
    // on a shared drive that lets you change files but not who may open them (Sources/FileReplacement.swift, fixedPermissions).
    static readonly bool FixedPermissions = Environment.GetEnvironmentVariable("STATSDIRECT_TEST_FIXED_PERMISSIONS") == "1";
    // Each gives 0, or the error number.
    static int SetList(string path, IntPtr list) => FixedPermissions ? NotPermitted : acl_set_file(path, ExtendedAcl, list) == 0 ? 0 : Marshal.GetLastPInvokeError();
    static int SetList(int fd, IntPtr list) => FixedPermissions ? NotPermitted : acl_set_fd_np(fd, list, ExtendedAcl) == 0 ? 0 : Marshal.GetLastPInvokeError();
    static int SetMode(string path, UnixFileMode mode) => FixedPermissions ? NotPermitted : chmod(path, (ushort)mode) == 0 ? 0 : Marshal.GetLastPInvokeError();
    static int SetMode(int fd, UnixFileMode mode) => FixedPermissions ? NotPermitted : fchmod(fd, (ushort)mode) == 0 ? 0 : Marshal.GetLastPInvokeError();
    // A refusal of the drive's, as by a shared drive that lets you change files but not who may open them.
    static bool ByDrive(int error) => error == NotPermitted || error == AccessDenied;
    // Whether a workbook's list needs no copying to a new version made in its folder (Windows 5.4.8, DocumentWrite.RulesSettled): the
    // drive keeps none, or the workbook has none of its own, only the entries its folder gives it.
    static bool Settled(IntPtr list) {
        if (list == IntPtr.Zero) return true;
        if (HasFlag(list, NoInherit)) return false;
        for (int which = 0; acl_get_entry(list, which, out var entry) == 0; which = -1)
            if (!HasFlag(entry, InheritedEntry)) return false;
        return true;
    }
    static IntPtr RequiredRules(string destination, bool replacing) {
        if (replacing) return AccessListOf(destination, destination);
        var folder = AccessListOf(Path.GetDirectoryName(destination), destination);
        if (folder != IntPtr.Zero) {
            try {
                return Entries(folder, e => HasFlag(e, FileInherit), entry => {
                    if (acl_get_flagset_np(entry, out var flags) != 0) return false;
                    foreach (var flag in new[] { FileInherit, DirectoryInherit, LimitInherit, OnlyInherit }) acl_delete_flag_np(flags, flag);
                    acl_add_flag_np(flags, InheritedEntry);
                    return acl_set_flagset_np(entry, flags) == 0;
                }, destination);
            } finally { acl_free(folder); }
        }
        return IntPtr.Zero;
    }

    // Check the ordered entries in their native representation, without translating users or groups to names.
    static bool SameRules(string staged, IntPtr expected, string destination) {
        var actual = AccessListOf(staged, destination);
        try {
            if (expected == IntPtr.Zero || actual == IntPtr.Zero) return actual == expected;
            nint size = acl_size(expected);
            if (size <= 0 || size > 1 << 20 || size != acl_size(actual)) return false;
            var required = new byte[(int)size];
            var found = new byte[(int)size];
            return acl_copy_ext(required, expected, size) == size && acl_copy_ext(found, actual, size) == size
                && required.AsSpan().SequenceEqual(found);
        } finally { if (actual != IntPtr.Zero) acl_free(actual); }
    }

    // If the drive fixes permissions, compare an empty file before putting any data in that directory.
    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    static void CheckStaging(string staging, string destination, string opened) {
        if (RemoveStagingAcl(staging)) return;
        bool replacing = File.Exists(destination);
        var required = RequiredRules(destination, replacing);
        try {
            if (!Settled(required)) throw RulesLost(destination, replacing);
            string probe = Path.Combine(staging, ".permissions");
            using var file = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1, FileOptions.DeleteOnClose);
            var bits = File.GetUnixFileMode(file.SafeFileHandle);
            if (replacing) {
                const UnixFileMode group = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute;
                if ((bits & ~File.GetUnixFileMode(destination)) != 0 ||
                    (bits & group) != 0 && GroupOf(probe) != GroupOf(destination)) throw RulesLost(destination);
            }
            if (opened != null && (bits & ~WorkbookPermissions(File.GetUnixFileMode(opened))) != 0) throw RulesLost(destination, replacing);
            if (!SameRules(probe, required, destination)) throw RulesLost(destination, replacing);
        } finally { if (required != IntPtr.Zero) acl_free(required); }
    }

    [DllImport("libSystem.B.dylib")]
    static extern nint acl_size(IntPtr acl);
    [DllImport("libSystem.B.dylib")]
    static extern nint acl_copy_ext([Out] byte[] buffer, IntPtr acl, nint size);
    const uint RenameExclusive = 0x4;
    const int InvalidArgument = 22, FileExists = 17;
    // Writes `staged` as the new workbook `destination` on a drive without an exclusive move, such as the exFAT or FAT drive of a
    // USB stick or memory card, where checking that the name is free and then moving could replace a file saved there in between
    // (pull request 77's second review), as Sources/FileReplacement.swift, copyToNewFile, does. Creating the file is the exclusive
    // step, so no other file is ever replaced. It is created readable and writable by its owner only, and given the new file's list
    // (`early`, worked out from the folder's own list, not left to the drive) before its bytes are written through the handle that
    // created it; it is visible, though incomplete, while they are written. Its mode and complete list follow. If any step fails,
    // or another program replaces or removes the file meanwhile, the save fails, and the file is removed only while it is still
    // the one StatsDirect created.
    static void CopyToNewFile(string staged, string destination, UnixFileMode mode, IntPtr early, IntPtr acl) {
        // The staged copy is StatsDirect's own: its list is removed and its mode reset so that it can be read.
        ClearAccessList(staged);
        int reset = SetMode(staged, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        if (reset != 0 && !ByDrive(reset)) throw AccessNotKept(destination);
        using var source = new FileStream(staged, FileMode.Open, FileAccess.Read);
        FileStream target;
        try {
            target = new FileStream(destination, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite });
        } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) {
            throw lstat(destination, new byte[256]) == 0 ? Appeared(destination) : NotAllowed(destination);
        }
        int fd = (int)target.SafeFileHandle.DangerousGetHandle();
        try {
            TestPause("created");
            // Where the drive does not let you change permissions, the new workbook has what its folder gives it (InstallWorkbook).
            bool copyList = true;
            if (early != IntPtr.Zero) {
                int error = SetList(fd, early);
                if (error != 0 && !ByDrive(error)) throw AccessNotKept(destination);
                copyList = error == 0;
            }
            source.CopyTo(target);
            target.Flush(true);
            if (!Names(destination, target.SafeFileHandle)) throw ReplacedMeanwhile(destination);
            int moded = SetMode(fd, mode);   // on such a drive the workbook stays readable and writable by its owner only
            if (moded != 0 && !ByDrive(moded)) throw AccessNotKept(destination);
            if (copyList && acl != IntPtr.Zero && SetList(fd, acl) != 0) throw AccessNotKept(destination);
        } catch {
            if (Names(destination, target.SafeFileHandle)) { try { File.Delete(destination); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            try { target.Dispose(); } catch (IOException) { }
            throw;
        }
        target.Dispose();
    }
    // Whether a path, a final link not followed, still names an open file: the same device and file number (st_dev at byte 0 and
    // st_ino at byte 8 of the arm64 struct stat), both read now, as an exFAT or FAT drive numbers a file anew once its first bytes
    // are written.
    static bool Names(string path, Microsoft.Win32.SafeHandles.SafeFileHandle handle) {
        byte[] open = new byte[256], now = new byte[256];
        return fstat((int)handle.DangerousGetHandle(), open) == 0 && lstat(path, now) == 0
            && BitConverter.ToInt32(open, 0) == BitConverter.ToInt32(now, 0) && BitConverter.ToUInt64(open, 8) == BitConverter.ToUInt64(now, 8);
    }
    // Tests only (Tests/test_excel_edges.py): when STATSDIRECT_SAVE_PAUSE names a folder, a save makes the file `point` there and
    // waits, for up to a minute, for `point`.go, so that a second save can run at that moment, as Sources/FileReplacement.swift,
    // testPause, does.
    static void TestPause(string point) {
        var folder = Environment.GetEnvironmentVariable("STATSDIRECT_SAVE_PAUSE");
        if (string.IsNullOrEmpty(folder)) return;
        var marker = Path.Combine(folder, point);
        File.WriteAllBytes(marker, Array.Empty<byte>());
        for (int waited = 0; waited < 3000 && !File.Exists(marker + ".go"); waited++) System.Threading.Thread.Sleep(20);
    }
    // The extended access-control list of `path`, or zero when it has none; the caller frees it.
    static IntPtr AccessListOf(string path, string destination) {
        var acl = acl_get_file(path, ExtendedAcl);
        if (acl == IntPtr.Zero) {
            int error = Marshal.GetLastPInvokeError();
            if (error != NoEntry && error != OperationNotSupported) throw AccessNotKept(destination);
        }
        return acl;
    }
    // The entries of `list` that pass `keep`, each copy adjusted by `adjust` (false when it could not be), as a new list (zero when none).
    static IntPtr Entries(IntPtr list, Func<IntPtr, bool> keep, Func<IntPtr, bool> adjust, string destination) {
        var result = acl_init(0);
        if (result == IntPtr.Zero) throw AccessNotKept(destination);
        int count = 0;
        try {
            for (int which = 0; acl_get_entry(list, which, out var entry) == 0; which = -1) {
                if (!keep(entry)) continue;
                if (acl_create_entry(ref result, out var copy) != 0 || acl_copy_entry(copy, entry) != 0 || !adjust(copy)) throw AccessNotKept(destination);
                count++;
            }
        } catch { acl_free(result); throw; }
        if (count > 0) return result;
        acl_free(result);
        return IntPtr.Zero;
    }
    static bool HasFlag(IntPtr entry, int flag) => acl_get_flagset_np(entry, out var flags) == 0 && acl_get_flag_np(flags, flag) == 1;
    // Deleting the file and changing its list: the rights a deny entry must not take away until the workbook is in place.
    const ulong MoveRights = (1 << 4) | (1 << 12);
    static bool Denies(IntPtr entry) => acl_get_tag_type(entry, out int tag) == 0 && tag == ExtendedDeny;
    // A deny entry that denies nothing but the move rights, so is left out until the workbook is in place.
    static bool OnlyBlocksMove(IntPtr entry) => Denies(entry) && acl_get_permset_mask_np(entry, out var mask) == 0 && (mask & ~MoveRights) == 0;
    // A deny entry's copy without the move rights; any other entry unchanged.
    static bool WithoutMoveRights(IntPtr entry) =>
        !Denies(entry) || (acl_get_permset_mask_np(entry, out var mask) == 0 && acl_set_permset_mask_np(entry, mask & ~MoveRights) == 0);
    static void ClearAccessList(string path) {
        var empty = acl_init(0);
        if (empty == IntPtr.Zero) return;
        acl_set_file(path, ExtendedAcl, empty);
        acl_free(empty);
    }
    static IOException NotAllowed(string destination) =>
        new($"StatsDirect could not save {Path.GetFileName(destination)}: the access settings of the file or its folder do not allow it to be replaced or added. Any existing file is unchanged. Save it under a new name or in another folder.");
    // st_gid of the arm64 struct stat, at byte 20 (dev_t, mode_t, nlink_t, ino_t, uid_t before it).
    static uint GroupOf(string path) {
        var buffer = new byte[256];
        if (stat(path, buffer) != 0) throw new IOException($"Could not read the access settings of {Path.GetFileName(path)}.");
        return BitConverter.ToUInt32(buffer, 20);
    }
    // The two refusals in Windows' words (StatsDirectUI/UI/DocumentWrite.cs, ChosenName).
    static IOException Appeared(string destination) =>
        new($"StatsDirect has not saved {Path.GetFileName(destination)}, because a file with that name appeared while it was being saved. That file is unchanged. Save again to replace it, or use another name.");
    static IOException Changed(string destination) =>
        new($"StatsDirect has not saved {Path.GetFileName(destination)}, because that file changed while it was being saved. The changed file is kept. Save again to replace it, or use another name.");

    // What was at a name as it was chosen for a save: nothing, or the version of a file that the user agreed to replace (Windows
    // 5.4.8, StatsDirectUI/UI/DocumentWrite.cs, ChosenName; Sources/FileReplacement.swift, ChosenName). The workbook is put there
    // only while that is still so: a name that was free is only ever added, a file that has changed since is kept and the save is
    // refused, and a file deleted meanwhile leaves a free name. A version is the file's contents, as a sync client can keep the time
    // and size, so a file whose time alone has changed is still replaced; its size and modification time stand in for a file over
    // 8 MB, one only in iCloud (reading it would download it) and one that cannot be read. The app looks as its save panel closes
    // and sends what it found (Request.Existing and Request.Chosen); without them the engine looks as the request starts.
    internal sealed class ChosenName {
        const long ReadInFull = 8L << 20;
        const uint Dataless = 0x40000000;   // SF_DATALESS in st_flags: the contents are only in the cloud
        readonly bool taken, anyVersion;
        readonly (long size, long seconds, long nanoseconds) stamp;
        readonly string sha256;             // lower-case hex; null: the contents were not read

        ChosenName(bool taken, bool anyVersion, (long size, long seconds, long nanoseconds) stamp, string sha256) {
            this.taken = taken; this.anyVersion = anyVersion; this.stamp = stamp; this.sha256 = sha256;
        }

        // Looks at `destination` now.
        internal static ChosenName Look(string destination) {
            var info = new byte[256];
            if (stat(destination, info) != 0) return new ChosenName(false, false, default, null);
            var found = Stamp(info);
            bool read = found.size <= ReadInFull && (BitConverter.ToUInt32(info, 116) & Dataless) == 0;
            return new ChosenName(true, false, found, read ? Contents(destination) : null);
        }

        // From a request: what the app sent, or (without it) a look now. Existing without Chosen is a file the app replaces
        // whatever its version, as before this rule.
        internal static ChosenName For(Request request) {
            if (request.Existing == null) return Look(Path.GetFullPath(request.Path));
            if (request.Existing == false) return new ChosenName(false, false, default, null);
            if (request.Chosen == null) return new ChosenName(true, true, default, null);
            var sent = request.Chosen;
            return new ChosenName(true, false, (sent.Size, sent.Seconds, sent.Nanoseconds), sent.Sha256?.ToLowerInvariant());
        }

        internal bool Taken => taken;

        // Just before the file at `destination` is replaced: throws unless it is still the version chosen.
        internal void Confirm(string destination) {
            if (anyVersion) return;
            var info = new byte[256];
            if (stat(destination, info) != 0) throw ReplacedMeanwhile(destination);
            if (!taken) throw Appeared(destination);
            bool unchanged = sha256 != null ? Contents(destination) == sha256 : Stamp(info) == stamp;
            if (!unchanged) throw Changed(destination);
        }

        // st_size at byte 96 and st_mtimespec at byte 48 of the 64-bit struct stat (as GroupOf reads st_gid at byte 20).
        static (long size, long seconds, long nanoseconds) Stamp(byte[] info) =>
            (BitConverter.ToInt64(info, 96), BitConverter.ToInt64(info, 48), BitConverter.ToInt64(info, 56));

        // The SHA-256 of a file's contents, or null when it cannot be read.
        static string Contents(string file) {
            try {
                using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input)).ToLowerInvariant();
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }
    }
    static IOException ReplacedMeanwhile(string destination) =>
        new($"StatsDirect could not save {Path.GetFileName(destination)}: another program replaced or removed the file while it was being saved, and what is there now was left unchanged. Save again, or save under a new name.");
    // Windows' words (StatsDirectUI/UI/DocumentWrite.cs, DocumentNotReplaceableException.RulesLost), for a Mac's drive. Windows
    // never refuses a new file there; the Mac can, when its staging folder would not pass the folder's permissions on.
    static IOException RulesLost(string destination, bool replacing = true) => new(replacing
        ? $"StatsDirect cannot save over {Path.GetFileName(destination)}, because the drive does not let you give the new version that file's own permissions. The file is unchanged. Use Save As to save under another name or in another folder."
        : $"StatsDirect cannot save {Path.GetFileName(destination)} here, because the drive does not let it give a new file this folder's permissions. Nothing was saved. Use Save As to save in another folder.");
    static IOException AccessNotKept(string destination) =>
        new($"StatsDirect could not keep the access settings of {Path.GetFileName(destination)}, so the file was not saved. Save it under a new name, or ask the folder's owner about its access settings.");

    // A Mac directory can inherit an ACL that grants access even when its POSIX mode is 0700.
    // Remove it from the empty staging directory before writing any workbook data. False where the drive does not let you change
    // permissions, as some shared drives do not: the folder then keeps what its own folder gives it, which is what a workbook saved
    // there has anyway (Windows 5.4.8); a workbook with rules of its own is then not saved over (Save, ExportXls).
    static bool RemoveStagingAcl(string staging) {
        var acl = acl_init(0);
        if (acl == IntPtr.Zero) throw new IOException("Could not allocate an ACL for private workbook staging.");
        try {
            int error = SetList(staging, acl);
            if (error == 0 || error == OperationNotSupported) return true;
            if (ByDrive(error)) return false;
            throw new IOException("Could not make the workbook staging directory private.");
        } finally { acl_free(acl); }
    }

    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern IntPtr acl_init(int count);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int acl_set_file([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int type, IntPtr acl);
    [DllImport("libSystem.B.dylib")]
    static extern int acl_free(IntPtr acl);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern IntPtr acl_get_file([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int type);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int stat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, byte[] buffer);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int lstat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, byte[] buffer);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int fstat(int fd, byte[] buffer);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int acl_set_fd_np(int fd, IntPtr acl, int type);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int chown([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint owner, uint group);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int chmod([MarshalAs(UnmanagedType.LPUTF8Str)] string path, ushort mode);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int fchmod(int fd, ushort mode);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int acl_get_entry(IntPtr acl, int entryId, out IntPtr entry);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int acl_get_tag_type(IntPtr entry, out int tag);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int acl_get_permset_mask_np(IntPtr entry, out ulong mask);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int acl_set_permset_mask_np(IntPtr entry, ulong mask);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int acl_get_flagset_np(IntPtr item, out IntPtr flagset);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int acl_get_flag_np(IntPtr flagset, int flag);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int acl_add_flag_np(IntPtr flagset, int flag);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int acl_delete_flag_np(IntPtr flagset, int flag);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int acl_set_flagset_np(IntPtr item, IntPtr flagset);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int acl_create_entry(ref IntPtr acl, out IntPtr entry);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int acl_copy_entry(IntPtr destination, IntPtr source);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int rename([MarshalAs(UnmanagedType.LPUTF8Str)] string from, [MarshalAs(UnmanagedType.LPUTF8Str)] string to);
    [DllImport("libSystem.B.dylib", SetLastError = true)]
    static extern int renamex_np([MarshalAs(UnmanagedType.LPUTF8Str)] string from, [MarshalAs(UnmanagedType.LPUTF8Str)] string to, uint flags);

    sealed class SheetInfo { public string Name; public string Entry; public bool Hidden; }
    // Part names in a package are case-insensitive and relationship targets are percent-encoded.
    static ZipArchiveEntry Entry(ZipArchive zip, string name) =>
        zip.GetEntry(name) ?? zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, name, StringComparison.OrdinalIgnoreCase));
    static string ResolveTarget(string target) => Uri.UnescapeDataString(new Uri(new Uri("http://xlsx/xl/workbook.xml"), target).AbsolutePath.TrimStart('/'));
    // A cell's cm is a one-based cellMetadata block, not a dynamic-array flag. Each rc
    // selects a one-based metadata type and a zero-based block in that type's futureMetadata.
    // Only trust the local XLDAPR extension. A missing or unsupported record stays unknown.
    static bool?[] ReadArrayMetadata(ZipArchive zip, XElement relationships, HashSet<int> richValues = null, Dictionary<int,int> richIndex = null) {
        const int limit = 4 * 1024 * 1024;
        XNamespace xda = "http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray";
        static int Index(string s) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int i) ? i : -1;
        static XElement[] Blocks(XElement section, string name) {
            if (section == null) return [];
            var blocks = section.Elements().ToArray();
            return blocks.All(x => x.Name == S + name) &&
                (section.Attribute("count") == null || Index((string)section.Attribute("count")) == blocks.Length) ? blocks : [];
        }
        static XElement Only(IEnumerable<XElement> elements) {
            var found = elements.Take(2).ToArray();
            return found.Length == 1 ? found[0] : null;
        }
        var link = Only(relationships.Elements(PackageRel+"Relationship")
            .Where(e => (string)e.Attribute("Type") == Rel.NamespaceName + "/sheetMetadata"));
        if (link == null || (string)link.Attribute("TargetMode") is not (null or "Internal") ||
            (string)link.Attribute("Target") is not string target || target.Length == 0 ||
            target.StartsWith("//",StringComparison.Ordinal) || target.IndexOfAny([':', '\\', '?', '#']) >= 0) return [];
        try {
            var path = ResolveTarget(target);
            var entries = zip.Entries.Where(e => string.Equals(e.FullName, path, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (entries.Length != 1 || entries[0].Length > limit) return [];
            using var stream = entries[0].Open();
            using var xml = XmlReader.Create(stream, new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = limit });
            var root = XElement.Load(xml);
            if (root.Name != S+"metadata") return [];
            var types = Blocks(Only(root.Elements(S+"metadataTypes")), "metadataType");
            if (richValues != null) {
                XNamespace rd = "http://schemas.microsoft.com/office/spreadsheetml/2017/richdata";
                var rich = Only(types.Where(e => (string)e.Attribute("name") == "XLRICHVALUE"));
                if (rich != null && !XmlFlag(rich,"cellMeta")) {
                    int t = Array.IndexOf(types,rich)+1;
                    var records = Blocks(Only(root.Elements(S+"futureMetadata").Where(e => (string)e.Attribute("name") == "XLRICHVALUE")), "bk");
                    var values = Blocks(Only(root.Elements(S+"valueMetadata")), "bk");
                    for (int i = 0; i < values.Length; i++) {
                        var rc = Only(values[i].Elements());
                        if (rc?.Name != S+"rc" || Index((string)rc.Attribute("t")) != t) continue;
                        int v = Index((string)rc.Attribute("v"));
                        if (v < 0 || v >= records.Length) continue;
                        var ext = Only(records[v].Elements(S+"extLst").Elements(S+"ext"));
                        if (string.Equals((string)ext?.Attribute("uri"), "{3e2802c4-a4d2-4d8b-9148-e3be6c30e623}", StringComparison.OrdinalIgnoreCase)
                            && Only(ext.Elements()) is { } block && block.Name == rd+"rvb" && Index((string)block.Attribute("i")) >= 0)
                            { richValues.Add(i+1); richIndex?.TryAdd(i+1, Index((string)block.Attribute("i"))); }
                    }
                }
            }
            var type = Only(types.Where(e => (string)e.Attribute("name") == "XLDAPR"));
            if (type == null || !XmlFlag(type, "cellMeta")) return [];
            int typeIndex = Array.IndexOf(types, type) + 1;
            var future = Blocks(Only(root.Elements(S+"futureMetadata").Where(e => (string)e.Attribute("name") == "XLDAPR")), "bk");
            var flags = new bool?[future.Length];
            for (int i = 0; i < future.Length; i++) {
                var ext = Only(future[i].Elements(S+"extLst").Elements(S+"ext"));
                if (!string.Equals((string)ext?.Attribute("uri"), DynamicUri, StringComparison.OrdinalIgnoreCase)) continue;
                var property = Only(ext.Elements());
                if (property?.Name != xda+"dynamicArrayProperties" || property.HasElements ||
                    (string)property.Attribute("fCollapsed") is not (null or "0" or "false")) continue;
                flags[i] = (string)property?.Attribute("fDynamic") switch { "1" or "true" => true, "0" or "false" => false, _ => null };
            }
            var cells = Blocks(Only(root.Elements(S+"cellMetadata")), "bk");
            var result = new bool?[cells.Length];
            for (int i = 0; i < cells.Length; i++) {
                var rc = Only(cells[i].Elements());
                if (rc?.Name != S+"rc" || Index((string)rc.Attribute("t")) != typeIndex) continue;
                int v = Index((string)rc.Attribute("v"));
                if (v >= 0 && v < flags.Length) result[i] = flags[v];
            }
            return result;
        } catch (Exception ex) when (ex is XmlException or IOException or InvalidDataException or UriFormatException) { return []; }
    }
    sealed class Package {
        public readonly List<SheetInfo> Sheets = new();
        public readonly List<string> SharedStrings = new();
        public readonly List<NumberFormat> StyleFormats = new();   // per cellXfs index, its number format's sections and their classes
        public bool Date1904, StructureProtected;
        public readonly List<CellStyle> DisplayStyles = new();
        // Per cellXfs index, the code of a format in which some number is a date, a time or a percentage; null for the others.
        public readonly List<string> ReadingCodes = new();
        public ViewSettings Defaults = new(GridLines:true, Headings:true);
        public readonly bool HasGraphAnchors;
        public readonly bool SingleNameError;
        public readonly HashSet<string> DefinedNames;
        readonly bool?[] arrayFlags = [];
        readonly HashSet<int> richValues = new();
        // For the formula engine only (WorkbookFormulaSession.cs): the error a cell's vm number stands for.
        readonly Dictionary<int,int> richErrorTypes = new();
        public int RichErrorType(XmlReader cell) => richErrorTypes.Count > 0 && cell.GetAttribute("t") == "e" &&
            int.TryParse(cell.GetAttribute("vm"), NumberStyles.None, CultureInfo.InvariantCulture, out int i) &&
            richErrorTypes.TryGetValue(i, out int type) ? type : -1;
        public bool RichError(XmlReader cell) => cell.GetAttribute("t") == "e" &&
            int.TryParse(cell.GetAttribute("vm"), NumberStyles.None, CultureInfo.InvariantCulture, out int i) && richValues.Contains(i);
        public bool DynamicCell(XmlReader cell) => DynamicArray(cell.GetAttribute("cm")) == true &&
            (cell.GetAttribute("vm") == null || RichError(cell)) && cell.AttributeCount ==
            1 + (cell.GetAttribute("t") == null ? 0 : 1) + (cell.GetAttribute("r") == null ? 0 : 1)
              + (cell.GetAttribute("s") == null ? 0 : 1) + (cell.GetAttribute("vm") == null ? 0 : 1);
        public bool? DynamicArray(string cm) {
            if (cm == null) return false;
            return int.TryParse(cm, NumberStyles.None, CultureInfo.InvariantCulture, out int index) &&
                index > 0 && index <= arrayFlags.Length ? arrayFlags[index - 1] : null;
        }
        public Package(ZipArchive zip, bool structureOnly = false, FormulaInputs inputs = null, CalculationInfo calculation = null,
                       bool saving = false) {
            XDocument Read(string name) { var entry = Entry(zip, name) ?? throw new Exception("The workbook is missing " + name + "."); using var s = entry.Open(); return XDocument.Load(s); }
            var book = Read("xl/workbook.xml");
            StructureProtected = (string)book.Root.Element(S + "workbookProtection")?.Attribute("lockStructure") is "1" or "true" or "on";
            if (inputs != null) foreach (var name in book.Root.Elements(S+"definedNames").Elements(S+"definedName"))
                inputs.Include(name.Value);
            HasGraphAnchors = book.Root.Elements(S+"definedNames").Elements(S+"definedName")
                .Any(n => GraphHidden(n) && GraphAnchorName((string)n.Attribute("name")));
            var relationships = Read("xl/_rels/workbook.xml.rels").Root;
            SingleNameError = HasSingleNameError(zip, relationships);
            var richIndex = formulaEngine && calculation != null ? new Dictionary<int,int>() : null;
            if (calculation != null || saving) arrayFlags = ReadArrayMetadata(zip, relationships, richValues, richIndex);
            if (richIndex?.Count > 0) ReadRichErrorTypes(zip, relationships, richIndex, richErrorTypes);
            var rels = relationships.Elements(PackageRel + "Relationship")
                .ToDictionary(e => (string)e.Attribute("Id"), e => (target: (string)e.Attribute("Target"), type: (string)e.Attribute("Type") ?? ""));
            Date1904 = (string)book.Root.Element(S + "workbookPr")?.Attribute("date1904") is "1" or "true";
            foreach (var sheet in book.Root.Element(S + "sheets")?.Elements(S + "sheet") ?? Enumerable.Empty<XElement>()) {
                var rid = (string)sheet.Attribute(Rel + "id");
                if (rid == null || !rels.TryGetValue(rid, out var rel)) continue;
                // Chart, dialog and macro sheets are not worksheets and hold no cells.
                if (!rel.type.EndsWith("/worksheet", StringComparison.OrdinalIgnoreCase)) continue;
                // Such as µ and μ, which have one capital letter: to this reader, the formula engine and the page they are one name.
                var name = (string)sheet.Attribute("name");
                if (Sheets.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) is { } same)
                    throw new InvalidDataException($"This workbook has the worksheets {same.Name} and {name}, which are the same name in capital letters. Rename one of them in another program, then open the workbook again.");
                Sheets.Add(new SheetInfo { Name = name, Entry = ResolveTarget(rel.target), Hidden = (string)sheet.Attribute("state") is "hidden" or "veryHidden" });
            }
            if (calculation != null) {
                calculation.TableNames(zip, Sheets);
                calculation.Workbook(book.Root, Sheets);
            }
            DefinedNames = calculation?.DefinedNames;
            string Part(string suffix) => rels.Values.Where(r => r.type.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)).Select(r => ResolveTarget(r.target)).FirstOrDefault(e => Entry(zip, e) != null);
            var shared = Part("/sharedStrings");
            if (shared != null && !structureOnly) ReadSharedStrings(Entry(zip, shared));
            var styles = Part("/styles");
            if (styles != null) ReadStyles(Read(styles), !structureOnly);
        }
        void ReadSharedStrings(ZipArchiveEntry entry) {
            using var stream = entry.Open();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { IgnoreWhitespace = false });
            while (reader.Read()) {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "si") continue;
                if (reader.IsEmptyElement) { SharedStrings.Add(""); continue; }
                SharedStrings.Add(ReadRichText(reader));
            }
        }
        void ReadStyles(XDocument styles, bool display) {
            var fonts = styles.Root.Element(S + "fonts")?.Elements(S + "font").ToList() ?? new();
            var fills = styles.Root.Element(S + "fills")?.Elements(S + "fill").ToList() ?? new();
            if (display && fonts.Count > 0) Defaults = new((string)fonts[0].Element(S+"name")?.Attribute("val"),
                (double?)fonts[0].Element(S+"sz")?.Attribute("val"), true, true);
            var custom = new Dictionary<int, string>();
            foreach (var f in styles.Root.Element(S + "numFmts")?.Elements(S + "numFmt") ?? Enumerable.Empty<XElement>())
                custom[(int)f.Attribute("numFmtId")] = (string)f.Attribute("formatCode") ?? "";
            foreach (var xf in styles.Root.Element(S + "cellXfs")?.Elements(S + "xf") ?? Enumerable.Empty<XElement>()) {
                int id = (int?)xf.Attribute("numFmtId") ?? 0;
                var format = ParseFormat(id, custom.TryGetValue(id, out var code) ? code : null);
                StyleFormats.Add(format);
                if (!display) continue;
                DisplayStyles.Add(DisplayStyle(xf, fonts, fills, code));
                ReadingCodes.Add(format.Plain ? null : code ?? BuiltInCodes.GetValueOrDefault(id) ??
                    format.KindFor(1) switch { FormatElapsed => "[h]:mm:ss", FormatTime => "h:mm:ss", _ => "yyyy-mm-dd" });
            }
        }
    }
    // Classes of number format: a plain number, a date or date-time, an elapsed time (a duration)
    // and a time of day (a time with no date). The first three share the cell kinds' numbers.
    public const byte FormatNumber = 1, FormatDate = 3, FormatElapsed = 4, FormatTime = 7;
    // Excel's built-in date and time formats, and custom codes with date or time tokens. In a code,
    // m or mm is minutes after an h or before an s, otherwise the month (Excel's rule); quoted
    // text, \x escapes, _x and *x padding and [...] blocks (colours, conditions, locales) are not
    // tokens, except a bracket holding one of h, m or s alone, repeated ([h], [hh], [mm], [ss]),
    // which is an elapsed time: [Magenta] and [Red] are colours (RULES 3.9). An unclosed [ runs to
    // the end of the code. Built-ins 46 ([h]:mm:ss) and 79 (Thai [h]:mm:ss) are the elapsed ones:
    // 45 (mm:ss) and 47 (mmss.0) wrap at the hour, so they are times of day, as are 32 and 33 in
    // every East Asian locale that defines them and Thai 75, 76, 78 and 80; the other East Asian
    // and Thai date formats (71 to 74, 77 and 81) are dates. ExcelDataReader names each built-in
    // by a code that this function classes as it classes the id, so a legacy file classes as an
    // .xlsx does (WorkbookImport.cs).
    // A number format's sections, separated by ; outside quotes, escapes and brackets, each with its class and any condition
    // ([<0], [>=100]) outside quotes; a built-in format without a code has one section. Only the section that applies to a
    // value counts, and its own class decides how the value is read (RULES 3.9, amendments 1 and 2, as Excel does). With a
    // condition in the first or second section, a section without a condition keeps its role, the first for positive values
    // and the second for negative ones: the first applies where it can, then the second, then the third, and of only two
    // sections the second applies wherever the first does not. Without conditions, the first is for a positive value, the
    // second for a negative one and the third for zero, where they exist (zero takes the first when there is no third, and a
    // negative the first when there is no second).
    public sealed class NumberFormat {
        readonly List<(byte kind, Func<double, bool> condition, bool percent)> sections;
        internal NumberFormat(List<(byte kind, Func<double, bool> condition, bool percent)> sections) { this.sections = sections; }
        public byte KindFor(double value) => KindFor(value, out _);
        public byte KindFor(double value, out bool percent) {
            percent = false;
            if (sections.Count == 0) return FormatNumber;
            if (sections[0].condition != null || sections.Count > 1 && sections[1].condition != null) {
                var (first, firstCondition, firstPercent) = sections[0];
                if (firstCondition != null ? firstCondition(value) : value > 0) { percent = firstPercent; return first; }
                if (sections.Count == 1) return FormatNumber;
                var (second, secondCondition, secondPercent) = sections[1];
                if (sections.Count == 2 || (secondCondition != null ? secondCondition(value) : value < 0)) { percent = secondPercent; return second; }
                percent = sections[2].percent;
                return sections[2].kind;
            }
            int index = value < 0 ? 1 : value == 0 ? 2 : 0;
            var section = index < sections.Count && index < 3 ? sections[index] : sections[0];
            percent = section.percent;
            return section.kind;
        }
        // Whether any section is a date, time or duration format.
        public bool DateLike => sections.Any(s => s.kind != FormatNumber);
        // Whether every number in this format is a plain number: no date, no time, no percentage.
        public bool Plain => sections.All(s => s.kind == FormatNumber && !s.percent);
    }
    static readonly Regex Condition = new(@"^\s*(<=|>=|<>|<|>|=)\s*([+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?)\s*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    public static NumberFormat ParseFormat(int id, string code) {
        if (code == null) return new NumberFormat(new() { (BuiltInKind(id), null, id is 9 or 10) });
        var sections = new List<(byte kind, Func<double, bool> condition, bool percent)>();
        int start = 0;
        Func<double, bool> condition = null;
        for (int i = 0; i <= code.Length; i++) {
            if (i == code.Length || code[i] == ';') {
                var kind = SectionKind(code.Substring(start, i - start), out var percent);
                sections.Add((kind, condition, kind == FormatNumber && percent));
                start = i + 1; condition = null; continue;
            }
            char ch = code[i];
            if (ch == '"') { int close = code.IndexOf('"', i + 1); i = close < 0 ? code.Length - 1 : close; continue; }
            if (ch is '\\' or '_' or '*') { if (i + 1 < code.Length) i++; continue; }   // never past the last section's end
            if (ch == '[') {
                int close = code.IndexOf(']', i); if (close < 0) close = code.Length;
                var m = Condition.Match(code.Substring(i + 1, close - i - 1));
                if (m.Success && condition == null && double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var bound)) {
                    string op = m.Groups[1].Value;
                    condition = op switch {
                        "<" => v => v < bound, ">" => v => v > bound, "=" => v => v == bound,
                        "<=" => v => v <= bound, ">=" => v => v >= bound, _ => v => v != bound };
                }
                i = Math.Min(close, code.Length - 1);   // on the ], or on the last character of an unclosed bracket
                continue;
            }
        }
        return new NumberFormat(sections);
    }
    // The class of a value in this format: the class of the section that applies to it.
    public static byte FormatKind(int id, string code, double value) => ParseFormat(id, code).KindFor(value);
    // The class of a positive value, for callers that have no value.
    public static byte FormatKind(int id, string code) => ParseFormat(id, code).KindFor(1);
    static byte BuiltInKind(int id) {
        if (id is 46 or 79) return FormatElapsed;   // [h]:mm:ss
        if (id is (>= 18 and <= 21) or 32 or 33 or 45 or 47 or 75 or 76 or 78 or 80) return FormatTime;   // 45 mm:ss and 47 mmss.0 wrap at the hour, as times of day do
        if (id is (>= 14 and <= 22) or (>= 27 and <= 36) or (>= 50 and <= 58) or (>= 71 and <= 81)) return FormatDate;
        return FormatNumber;
    }
    // The class of one section: y, d, h, s; m for m or mm, M for mmm and longer (always the month), a for AM/PM or A/P; m or mm
    // is the minute after an h or before an s, otherwise the month. Quoted text, \x escapes, _x and *x padding and [...]
    // blocks (colours, conditions, locales) are not tokens, except [h], [m] and [s] repeated, which make an elapsed time.
    static byte SectionKind(string code, out bool percent) {
        percent = false;
        var tokens = new List<char>();
        for (int i = 0; i < code.Length; i++) {
            char ch = code[i];
            if (ch == '"') { int end = code.IndexOf('"', i + 1); i = end < 0 ? code.Length : end; continue; }
            if (ch is '\\' or '_' or '*') { i++; continue; }
            if (ch == '[') {
                // A code ending in an unclosed [ (another program can write "0.00[") must not fail the whole workbook.
                int end = code.IndexOf(']', i); if (end < 0) end = code.Length;
                var inner = code.Substring(i + 1, end - i - 1).ToLowerInvariant();
                if (inner.Length > 0 && inner[0] is 'h' or 'm' or 's' && inner.All(c => c == inner[0])) return FormatElapsed;
                i = end; continue;
            }
            if (ch == '%') { percent = true; continue; }
            if (string.Compare(code, i, "AM/PM", 0, 5, StringComparison.OrdinalIgnoreCase) == 0) { tokens.Add('a'); i += 4; continue; }
            if (string.Compare(code, i, "A/P", 0, 3, StringComparison.OrdinalIgnoreCase) == 0) { tokens.Add('a'); i += 2; continue; }
            char l = char.ToLowerInvariant(ch);
            if (l is not ('y' or 'm' or 'd' or 'h' or 's')) continue;
            int run = 1; while (i + 1 < code.Length && char.ToLowerInvariant(code[i + 1]) == l) { i++; run++; }
            tokens.Add(l == 'm' && run > 2 ? 'M' : l);
        }
        bool date = false, time = false;
        for (int t = 0; t < tokens.Count; t++) {
            switch (tokens[t]) {
                case 'y' or 'd' or 'M': date = true; break;
                case 'h' or 's' or 'a': time = true; break;
                case 'm' when t > 0 && tokens[t - 1] == 'h' || t + 1 < tokens.Count && tokens[t + 1] == 's': time = true; break;
                case 'm': date = true; break;
            }
        }
        return date ? FormatDate : time ? FormatTime : FormatNumber;
    }
    // With a copied range (WorkbookClipboard.cs), only its cells are read, each with its number format as its extra text.
    // An invalidated error cache on a scalar, spill owner or child is evidence of uncertainty.
    // Keep a refusal only, adjacent to its formula, never a substitute value.
    // Comments are not formula attributes, cell notes or inputs to Excel.
    const string SpillRecheck = "StatsDirect:recheck-array-v1";
    // A result that disagreed with the value the file held, written when a save drops that value. It keeps the question open:
    // on reopening, the page holds the results until the user has reviewed them again. Excel drops the comment when it saves,
    // and its new values are then compared afresh.
    const string HeldResult = "StatsDirect:held-result-v1";
    // Excel can put <f ca="1"/> before the cached value of a spill child. Recognise this recalculation
    // request only inside a verified dynamic range with both recalculation flags on the owner.
    // On import defer the decision until all ranges are known. The writer checks the source independently.
    static bool RecalculatesChildren(XmlReader f) =>
        !f.IsEmptyElement && f.GetAttribute("aca") == "1" && f.GetAttribute("ca") == "1";

    static bool PossibleRecalcChild(XmlReader cell, Package package) =>
        cell.NamespaceURI == MainNs && cell.GetAttribute("r") != null &&
        cell.GetAttribute("t") is null or "n" or "b" or "e" or "str" &&
        (cell.GetAttribute("vm") == null || package.RichError(cell)) && cell.AttributeCount ==
        1 + (cell.GetAttribute("t") == null ? 0 : 1) + (cell.GetAttribute("s") == null ? 0 : 1)
          + (cell.GetAttribute("vm") == null ? 0 : 1);

    static bool RecalcChildElement(XmlReader reader, int index) => index switch {
        0 => reader.LocalName == "f" && reader.IsEmptyElement && ScalarRecalcFlag(reader),
        1 => reader.LocalName == "v" && !reader.HasAttributes && reader.NamespaceURI == MainNs,
        _ => false
    };

    static void ReadSheet(ZipArchive zip, Package package, SheetInfo info, SheetData data, ref int count, ref int formulaCount, ref int rows, ref int cols, bool valuesOnly = false, FormulaRegion copied = null) {
        var entry = Entry(zip, info.Entry) ?? throw new Exception("The worksheet part " + info.Entry + " is missing.");
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { IgnoreWhitespace = true });
        var shared = new Dictionary<string, (string formula, int row, int col)>();  // shared formula masters by si
        int rowNumber = 0, colNumber = 0;
        List<(ColumnData column, int index)> recalcMarkers = null;
        bool hasRecalcRange = false;
        // Excel also writes hidden="1" on rows excluded by an active filter.
        // Keep the metadata even when cell values are written to sparse snapshots.
        bool Set(string key) => reader.GetAttribute(key) is "1" or "true" or "on";
        bool Zero(string key) => double.TryParse(reader.GetAttribute(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n == 0;
        // Rows hidden by default (as when every row below the data is hidden): the file then writes out the rows that are shown,
        // so a row it does not write is hidden and a row it writes is hidden only when it says so.
        bool hiddenByDefault = false, noDefaultHeight = false;
        int nextRow = 0;
        void HideUnwritten(int before) { if (hiddenByDefault && before > nextRow) data.Hide(false, nextRow, before - 1); }
        while (reader.Read()) {
            if (reader.NodeType != XmlNodeType.Element || reader.NamespaceURI != MainNs) continue;
            if (reader.LocalName == "sheetData") break;
            if (!valuesOnly && reader.LocalName == "sheetPr" && Set("filterMode")) data.FilterMode = true;
            if (!valuesOnly && reader.LocalName == "sheetView" && data.Settings == null)
                data.Settings = package.Defaults with { GridLines = reader.GetAttribute("showGridLines") is not ("0" or "false" or "off"),
                    Headings = reader.GetAttribute("showRowColHeaders") is not ("0" or "false" or "off") };
            if (!valuesOnly && reader.LocalName == "pane" && reader.GetAttribute("state") is "frozen" or "frozenSplit" && data.Freeze == null) {
                int.TryParse(reader.GetAttribute("xSplit"), out int x);
                int.TryParse(reader.GetAttribute("ySplit"), out int y);
                if (x >= 0 && x < MaxCols && y >= 0 && y < MaxRows) data.Freeze = new(x, y);
            }
            if (!valuesOnly && reader.LocalName == "col" && double.TryParse(reader.GetAttribute("width"), NumberStyles.Float, CultureInfo.InvariantCulture, out double width)
                && width > 0 && width <= 255 && int.TryParse(reader.GetAttribute("min"), out int start) && int.TryParse(reader.GetAttribute("max"), out int end)
                && start >= 1 && start <= end && end <= MaxCols && data.Widths.Count + end - start < MaxCols)
                for (int c = start - 1; c < end; c++) data.Widths.Add(new(c, width));
            if (reader.LocalName == "sheetFormatPr") { noDefaultHeight = Zero("defaultRowHeight"); hiddenByDefault = noDefaultHeight || Set("zeroHeight"); }
            if (reader.LocalName == "col" && (Set("hidden") || Zero("width"))) {
                if (int.TryParse(reader.GetAttribute("min"), out var first) && int.TryParse(reader.GetAttribute("max"), out var last)
                    && first >= 1 && last >= first && last <= MaxCols) data.Hide(true, first - 1, last - 1);
                else data.Hide(true, 0, MaxCols - 1);
            }
        }
        if (reader.EOF) return;
        if (reader.IsEmptyElement) {
            HideUnwritten(MaxRows);
            if (!valuesOnly) ReadAfterData(reader, data);
            return;
        }
        int depth = reader.Depth;
        while (reader.Read()) {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) break;
            if (reader.NodeType != XmlNodeType.Element) continue;
            if (reader.LocalName == "row") {
                rowNumber = int.TryParse(reader.GetAttribute("r"), NumberStyles.None, CultureInfo.InvariantCulture, out var rn) ? rn : rowNumber + 1;
                if (copied != null && rowNumber - 1 > copied.LastRow) break;
                HideUnwritten(rowNumber - 1);
                nextRow = Math.Max(nextRow, rowNumber);
                if (Set("hidden") || Zero("ht") || noDefaultHeight && reader.GetAttribute("ht") == null) data.Hide(false, rowNumber - 1, rowNumber - 1);
                colNumber = 0;
                continue;
            }
            if (reader.LocalName != "c") continue;
            var address = reader.GetAttribute("r");
            if (address != null) { var (r, c) = ParseAddress(address); if (r > 0) rowNumber = r; colNumber = c; } else colNumber++;
            if (copied != null && (rowNumber - 1 < copied.FirstRow || rowNumber - 1 > copied.LastRow || colNumber - 1 < copied.FirstColumn || colNumber - 1 > copied.LastColumn)) continue;
            string type = reader.GetAttribute("t"), style = reader.GetAttribute("s"), cm = reader.GetAttribute("cm");
            if (formulaEngine && type == "e" && package.RichErrorType(reader) is int richErrorType and >= 0)
                (data.RichErrors ??= new()).Add((rowNumber - 1, colNumber - 1, richErrorType));
            if (!valuesOnly && style != null && int.TryParse(style, out int id) && id >= 0 && id < package.DisplayStyles.Count &&
                rowNumber > 0 && colNumber > 0 && rowNumber <= MaxRows && colNumber <= MaxCols) {
                bool known = false;
                if (id > 0 && package.DisplayStyles[id] is CellStyle display) {
                    if (data.Styles.Count < DisplayStyleLimit) { data.Styles.Add(display with { Row = rowNumber - 1, Col = colNumber - 1 }); known = display.NumberFormat != null; }
                    else data.StylesOmitted = true;
                }
                if (!known && package.ReadingCodes[id] is string code) (data.NumberFormats ??= new()).Add(colNumber - 1, rowNumber - 1, code);
            }
            string value = null, formula = "", inline = null; bool hasFormula = false;
            string vm = reader.GetAttribute("vm");
            bool dynamicCell = cm != null && package.DynamicCell(reader), dynamicFormula = false;
            bool special = !dynamicCell && (cm != null || vm != null && !(package.SingleNameError && MacNameErrorCell(reader)));
            bool recalc = false, priorError = false, priorDifference = false;
            bool marker = hasRecalcRange && cm == null && PossibleRecalcChild(reader, package), recalcRange = false;
            int elements = 0;
            if (!reader.IsEmptyElement) {
                int cellDepth = reader.Depth;
                reader.Read();
                while (!reader.EOF && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == cellDepth)) {
                    if (reader.NodeType == XmlNodeType.Comment && reader.Value == SpillRecheck) priorError = true;
                    if (reader.NodeType == XmlNodeType.Comment && reader.Value == HeldResult) priorDifference = true;
                    if (reader.NodeType != XmlNodeType.Element) { reader.Read(); continue; }
                    if (marker) marker = RecalcChildElement(reader, elements++);
                    if (reader.LocalName == "v") {
                        if (vm != null && (!hasFormula || value != null || reader.HasAttributes || reader.NamespaceURI != MainNs)) special = true;
                        value = reader.ReadElementContentAsString(); continue;
                    }
                    if (reader.LocalName == "f") {
                        recalc = ScalarRecalcFlag(reader);
                        dynamicFormula = dynamicCell && DynamicFormula(reader, rowNumber-1, colNumber-1);
                        special |= hasFormula || reader.HasAttributes && !recalc && !dynamicFormula || reader.NamespaceURI != MainNs;
                        hasFormula = true;
                        string ft = reader.GetAttribute("t"), si = reader.GetAttribute("si");
                        // Even a valid cm on a normal <f> does not make it spill. Excel
                        // requires t="array" as well. Keep fixed one-cell CSE ranges.
                        if (!valuesOnly && (ft is "array" or "dataTable" || cm != null && package.DynamicArray(cm) == null)) {
                            var region = FormulaResultRegion(reader.GetAttribute("ref"));
                            bool aligned = region != null && region.FirstRow == rowNumber-1 && region.FirstColumn == colNumber-1;
                            var arrayKind = !aligned || reader.NamespaceURI != MainNs ? "unknown" : ft switch {
                                "dataTable" => "dataTable",
                                "array" => package.DynamicArray(cm) switch { true => "dynamic", false => "fixed", null => "unknown" },
                                _ => "unknown"
                            };
                            if (region != null) {
                                data.FormulaRegions.Add(region with { ArrayKind = arrayKind });
                                recalcRange = dynamicFormula && RecalculatesChildren(reader);
                                rows = Math.Max(rows, region.LastRow + 1); cols = Math.Max(cols, region.LastColumn + 1);
                            }
                            if (!aligned && rowNumber is > 0 and <= MaxRows && colNumber is > 0 and <= MaxCols)
                                data.FormulaRegions.Add(new FormulaRegion(rowNumber-1,rowNumber-1,colNumber-1,colNumber-1,"unknown"));
                        }
                        string raw = reader.ReadElementContentAsString(), text = PlainSpelling(raw);
                        data.HasRates |= raw.Contains("IRR", StringComparison.OrdinalIgnoreCase);
                        if (!valuesOnly && raw.Length > 0 && (!data.SpellFormulas || ft == "shared")) {
                            if (raw != FileSpelling(raw, out bool namesSheet, package.DefinedNames)) data.SpellFormulas = true;
                            if (ft == "shared" && namesSheet && si != null) {
                                data.SpellFormulas = true;
                                (data.ForeignMasters ??= new())[si] = new(text, rowNumber, colNumber);
                            }
                        }
                        if (ft == "shared" && si != null) {
                            if (text.Length > 0) shared[si] = (text, rowNumber, colNumber);
                            else if (shared.TryGetValue(si, out var master)) text = ShiftFormula(master.formula, rowNumber - master.row, colNumber - master.col);
                        }
                        formula = text; continue;
                    }
                    if (reader.LocalName == "is") { inline = reader.IsEmptyElement ? "" : ReadRichText(reader); reader.Read(); continue; }
                    special = true;
                    reader.Skip();
                }
            }
            if (valuesOnly) { hasFormula = false; formula = ""; }   // a data copy keeps a formula's saved result alone
            if (dynamicCell && (!dynamicFormula || inline != null || vm != null && value == null)) special = true;
            if (vm != null && !dynamicFormula && (!recalc || value != "#NAME?" || inline != null || !MacNameErrorFormula(formula))) special = true;
            // A marker can only add a hold, so it counts on every form of formula: a filled-down or array formula as well.
            if (priorError && hasFormula && string.IsNullOrEmpty(value)) {
                if (dynamicFormula) data.PriorArrayErrors.Add(new[] { colNumber - 1, rowNumber - 1 });
                else if (formula.Length > 0) data.PriorFormulaErrors.Add(new[] { colNumber - 1, rowNumber - 1 });
            }
            if (priorDifference && hasFormula && string.IsNullOrEmpty(value) && formula.Length > 0)
                data.PriorDifferences.Add(new[] { colNumber - 1, rowNumber - 1 });
            if (recalcRange && !special && !string.IsNullOrWhiteSpace(formula)) {
                data.FormulaRegions[^1] = data.FormulaRegions[^1] with { RecalculatesChildren = true };
                hasRecalcRange = true;
            }
            marker = marker && elements == 2 && (value?.Length > 0 || type == "str") && !priorError && !priorDifference;
            if (hasFormula && !marker && (special || formula.Length == 0)) data.ProtectedFormulaCells.Add(new[] { colNumber - 1, rowNumber - 1 });
            if (hasFormula && formula.Length == 0) formula = "=";  // a formula without text still protects the cell
            // Empty saved text (t="str" with <v></v> or <v/>) is distinct from no saved result. Keep it even when the
            // formula belongs to an array/spill or data-table anchor elsewhere, whose result region names this cell.
            // An untyped empty <v/> as openpyxl writes every formula is not a saved empty-text result.
            string extra = !valuesOnly && type == "str" && value?.Length == 0 ? SavedEmptyExtra : "";
            byte kind; double num = double.NaN; string cellText;
            if (type == "s") { kind = 2; cellText = value != null && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var si) && si < package.SharedStrings.Count ? package.SharedStrings[si] : ""; }
            else if (type == "inlineStr") { kind = 2; cellText = inline ?? ""; }
            else if (type == "str") { kind = 2; cellText = Unescape(value ?? ""); }
            else if (type == "b") { kind = 5; cellText = value == "1" ? "TRUE" : value == "0" ? "FALSE" : value ?? ""; if (cellText.Length == 0) kind = 0; }
            else if (type == "e") { kind = 6; cellText = value ?? ""; }
            else if (type == "d") IsoDateText(value ?? "", out kind, out cellText);
            else if (string.IsNullOrEmpty(value)) { kind = 0; cellText = ""; }
            else {
                // A value that is not a finite number keeps the file's text, NaN, INF and 1e999 included (.NET reads some of
                // them as non-finite doubles, which the grid would show as blank cells).
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out num) || !double.IsFinite(num)) { kind = 2; cellText = value; num = double.NaN; }
                else {
                    // Only the section of the number format that applies to this value counts (RULES 3.9, amendment 1).
                    bool percent = false;
                    byte format = style != null && int.TryParse(style, NumberStyles.None, CultureInfo.InvariantCulture, out var sx) && sx < package.StyleFormats.Count ? package.StyleFormats[sx].KindFor(num, out percent) : FormatNumber;
                    if (percent) extra = PercentExtra;
                    kind = 1; cellText = "";
                    // A number with date/time formatting can exceed that format's
                    // representable range. Keep the numeric value readable instead
                    // of rejecting the whole workbook because of its display style.
                    if (format != FormatNumber && TryDateTimeText(num, format, package.Date1904, out var timeKind, out var timeText)) { kind = timeKind; cellText = timeText; }
                }
            }
            if (kind == 0 && !hasFormula && extra.Length == 0) continue;
            if (cellText.Length == 0 && kind != 1) kind = 0;
            if (kind == 0 && valuesOnly) continue;   // empty text too, as the compatibility reader leaves it out
            if (copied != null) extra = int.TryParse(style, NumberStyles.None, CultureInfo.InvariantCulture, out int xf) ? package.DisplayStyles.ElementAtOrDefault(xf)?.NumberFormat ?? "" : "";
            int row0 = rowNumber - 1, col0 = colNumber - 1;
            if (row0 < 0 || col0 < 0 || row0 >= MaxRows || col0 >= MaxCols) continue;
            var column = data.Column(col0);
            column.Add(row0, kind, num, cellText, formula, extra);
            if (marker) (recalcMarkers ??= new()).Add((column, column.Formulas.Count - 1));
            count++; if (formula.Length > 0) formulaCount++;
            rows = Math.Max(rows, row0 + 1); cols = Math.Max(cols, col0 + 1);
        }
        if (recalcMarkers != null) {
            var covered = RegionCoverage(AreApart(data.FormulaRegions)
                ? data.FormulaRegions.Where(a => a.RecalculatesChildren).ToList() : new());
            foreach (var (column, index) in recalcMarkers) {
                int row = column.Rows[column.Formulas[index].Key];
                // Remove only this occurrence. Everything else, including any other empty formula, stays protected.
                if (covered(row, column.Col)) column.Formulas[index] = default;
                else data.ProtectedFormulaCells.Add(new[] { column.Col, row });
            }
            foreach (var column in data.Columns.Values)
                formulaCount -= column.Formulas.RemoveAll(f => f.Value == null);
        }
        HideUnwritten(MaxRows);
        if (!valuesOnly) ReadAfterData(reader, data);
    }
    // Excel stores merges after sheetData. Graphical models must skip the entire merged heading, including its anchor.
    // Keep rectangles in the file's coordinates without materialising cells or changing the sheet's used dimensions.
    static void ReadAfterData(XmlReader reader, SheetData data) {
        while (reader.Read()) {
            if (reader.NodeType != XmlNodeType.Element || reader.NamespaceURI != MainNs || reader.Depth != 1) continue;
            if (reader.LocalName == "sheetProtection" && reader.GetAttribute("sheet") is "1" or "true" or "on") {
                data.Locked = true;
                data.LockProtected = reader.GetAttribute("password") != null || reader.GetAttribute("hashValue") != null ||
                    reader.GetAttribute("algorithmName") != null || reader.GetAttribute("saltValue") != null;
            } else if (reader.LocalName == "tableParts") {
                data.TableParts = data.FilterBlocked = true;
                using var parts = reader.ReadSubtree();
                while (parts.Read()) if (parts.NodeType == XmlNodeType.Element && parts.NamespaceURI == MainNs && parts.LocalName == "tablePart")
                    data.TableIds.Add(parts.GetAttribute("id",Rel.NamespaceName));
            } else if (reader.LocalName == "autoFilter") {
                if (!data.FilterMode) {
                    // Without the worksheet marker this is never a StatsDirect-owned
                    // filter. Inspect only the filter criteria, not the sort settings.
                    data.FilterBlocked = true;
                    using var subtree = reader.ReadSubtree();
                    while (subtree.Read()) if (subtree.Depth > 0) {
                        data.FilterRowsBlocked = true;
                        if (subtree.NodeType == XmlNodeType.Element && subtree.LocalName == "filterColumn" &&
                            subtree.NamespaceURI == MainNs && !subtree.IsEmptyElement) data.FilterCriterion = true;
                    }
                    continue;
                }
                var filter = ReadFilter(reader, data.HiddenSpans, out bool active);
                data.FilterRowsBlocked |= active;
                if (filter == null || !data.FilterMode || data.AutoFilter != null) data.FilterBlocked = true;
                else data.AutoFilter = filter;
            } else if (reader.LocalName == "pageMargins") {
                double? Read(string key, double? fallback) =>
                    double.TryParse(reader.GetAttribute(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) &&
                    n >= 0 && n <= 100 ? n : fallback;
                var page = data.PageSetup;
                data.PageSetup = page with { Top = Read("top", page.Top), Bottom = Read("bottom", page.Bottom),
                    Left = Read("left", page.Left), Right = Read("right", page.Right) };
            } else if (reader.LocalName == "pageSetup") {
                data.PageSetup = data.PageSetup with {
                    Orientation = reader.GetAttribute("orientation") == "landscape" ? "landscape" : "portrait",
                    BlackAndWhite = reader.GetAttribute("blackAndWhite") is "1" or "true" or "on"
                };
            } else if (reader.LocalName == "hyperlinks") {
                // Only cell positions go to the grid. Never read or send link targets.
                using var links = reader.ReadSubtree();
                while (links.ReadToFollowing("hyperlink", MainNs)) {
                    var region = FormulaResultRegion(links.GetAttribute("ref"));
                    if (region == null || region.FirstColumn != region.LastColumn || region.FirstRow != region.LastRow ||
                        data.HyperlinkCells.Count >= 65536) {
                        data.HyperlinkSortBlocked = true;
                        break;
                    }
                    data.HyperlinkCells.Add(region);
                }
            } else if (reader.LocalName == "mergeCells") {
                using var merges = reader.ReadSubtree();
                while (merges.ReadToFollowing("mergeCell", MainNs)) {
                    var region = FormulaResultRegion(merges.GetAttribute("ref"));
                    if (region == null) {
                        // An unreadable merge makes heading positions uncertain. Keep ordinary workbook handling intact.
                        data.MergedRegions.Clear();
                        data.MergedRegions.Add(new FormulaRegion(0, MaxRows - 1, 0, MaxCols - 1));
                        break;
                    }
                    data.MergedRegions.Add(region);
                }
            }
        }
    }
    static FormulaRegion FormulaResultRegion(string reference) {
        if (reference == null || !Regex.IsMatch(reference, @"^\$?[A-Za-z]{1,3}\$?[1-9][0-9]{0,6}(?::\$?[A-Za-z]{1,3}\$?[1-9][0-9]{0,6})?\z"))
            return null;
        var ends = reference.Replace("$", "").Split(':');
        var (r1, c1) = ParseAddress(ends[0]); var (r2, c2) = ParseAddress(ends[^1]);
        if (r1 > MaxRows || r2 > MaxRows || c1 > MaxCols || c2 > MaxCols) return null;
        return new FormulaRegion(Math.Min(r1, r2) - 1, Math.Max(r1, r2) - 1, Math.Min(c1, c2) - 1, Math.Max(c1, c2) - 1);
    }
    // Concatenates the text runs of an <is> or <si> element (phonetic runs excluded). The
    // reader starts on the element and finishes on its end tag.
    static string ReadRichText(XmlReader reader) {
        var text = new StringBuilder(); int depth = reader.Depth;
        reader.Read();
        while (!reader.EOF && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)) {
            if (reader.NodeType == XmlNodeType.Element) {
                if (reader.LocalName == "rPh") { reader.Skip(); continue; }
                if (reader.LocalName == "t") { text.Append(reader.ReadElementContentAsString()); continue; }
            }
            reader.Read();
        }
        return Unescape(text.ToString());
    }
    // Excel stores characters that XML cannot hold as _xHHHH_ (and a literal _x as _x005F_x).
    static readonly Regex Escaped = new(@"_x([0-9A-Fa-f]{4})_", RegexOptions.Compiled);
    public static string Unescape(string text) => text.Contains("_x") ? Escaped.Replace(text, m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString()) : text;
    // Text Excel cannot store verbatim is written with Excel's _xHHHH_ escapes, as Excel writes it: a character XML cannot hold,
    // and a carriage return, which an XML reader would turn into a line feed (so "a\r\nb", "a\rb" and "a\nb" stay distinct). An
    // underscore that would begin an escape when the text is read back is written _x005F_: one followed by xHHHH and then an
    // underscore (overlapping ones too: _x005F_x0041_ begins two), or by xHHHH and then a character written as an escape, whose
    // own underscore would otherwise close it (reliability audit A7).
    public static string Escape(string text) {
        int n = text.Length;
        bool Escapes(int i) {
            char ch = text[i];
            if (ch == '\r') return true;
            if (char.IsHighSurrogate(ch)) return i + 1 >= n || !char.IsLowSurrogate(text[i + 1]);
            if (char.IsLowSurrogate(ch)) return i == 0 || !char.IsHighSurrogate(text[i - 1]);
            return !XmlConvert.IsXmlChar(ch);
        }
        bool BeginsEscape(int i) {
            if (text[i] != '_' || i + 6 >= n || text[i + 1] != 'x') return false;
            for (int k = i + 2; k < i + 6; k++) if (!char.IsAsciiHexDigit(text[k])) return false;
            return text[i + 6] == '_' || Escapes(i + 6);
        }
        int first = 0;
        while (first < n && !Escapes(first) && !BeginsEscape(first)) first++;
        if (first == n) return text;
        var result = new StringBuilder(n + 16).Append(text, 0, first);
        for (int i = first; i < n; i++) {
            if (Escapes(i)) result.Append("_x").Append(((int)text[i]).ToString("X4")).Append('_');
            else if (BeginsEscape(i)) result.Append("_x005F_");
            else result.Append(text[i]);
        }
        return result.ToString();
    }
    // XML parts are written with carriage returns as character references, so a carriage return that an unedited cell holds
    // (read from &#xD;) is not turned into a line feed when the part is written again (reliability audit A7).
    static XmlWriterSettings PartSettings(bool indent = false) =>
        new() { Encoding = new UTF8Encoding(false), OmitXmlDeclaration = false, Indent = indent, NewLineHandling = NewLineHandling.Entitize };
    // Every carriage return left in serialized XML came from a character reference: the reader turns literal ones into line feeds.
    static string KeepReturns(string xml) => xml.Contains('\r') ? xml.Replace("\r", "&#xD;") : xml;
    static void SavePart(XDocument doc, Stream stream) { using var writer = XmlWriter.Create(stream, PartSettings(indent: true)); doc.Save(writer); }
    public static (int row, int col) ParseAddress(string address) {
        int col = 0, i = 0;
        while (i < address.Length && char.IsLetter(address[i])) { col = col * 26 + char.ToUpperInvariant(address[i]) - 'A' + 1; i++; }
        int row = int.TryParse(address.Substring(i), NumberStyles.None, CultureInfo.InvariantCulture, out var r) ? r : 0;
        return (row, col);
    }
    public static string ColumnName(int col) {  // 1-based
        var name = ""; while (col > 0) { col--; name = (char)('A' + col % 26) + name; col /= 26; } return name;
    }
    // The kind and text of a number shown with a date or time format (RULES 3.9, with the answers agreed with Windows on
    // 21 November 2026): a duration (kind 4) for an elapsed format; a time of day (kind 4) for a time format without a date
    // and a value from 0 up to one day; otherwise a date-time (kind 3). False when the value stays a number, as Excel shows
    // ##### for it: a duration of more days, of either sign, than the serial of the last day of its date system (9999-12-31);
    // a negative value in a date or time format; a date or date-time beyond that last day, or in the 1900 system before its
    // first day, 1900-01-01. A duration and a time of day are judged on the value itself, and only then rounded to the
    // millisecond, so 0.999999999 in h:mm:ss is a time of day that reads 1.00:00:00, which the grid writes as 24:00:00. A date or
    // date-time is judged rounded to the millisecond, as its text is, so 0.9999999999 in yyyy-mm-dd hh:mm:ss is 1900-01-01.
    static bool TryDateTimeText(double serial, byte format, bool date1904, out byte kind, out string text) {
        kind = 4; text = null;
        if (!double.IsFinite(serial)) return false;
        if (format == FormatElapsed) return !DurationBeyondLastDay(serial, date1904) && (text = DurationText(serial)) != null;
        if (serial < 0) return false;
        if (format == FormatTime && serial < 1) return (text = DurationText(serial)) != null;
        double ms = Milliseconds(serial);
        // The 1900 system's first day is serial 1, 1900-01-01: Excel shows serial 0 as 1900-01-00, so a value below one day in a
        // date or date-time format is a number (amendment 1 of the shared rules). The 1904 system's first day is serial 0.
        if (ms >= (LastDay(date1904) + 1) * MillisecondsPerDay || !date1904 && ms < MillisecondsPerDay) return false;
        kind = 3; text = SerialDateText((long)ms, date1904);
        return true;
    }
    const string LeapDay1900 = "1900-02-29";
    const double MillisecondsPerDay = 86_400_000d;
    // A serial number of days in whole milliseconds, rounded half away from zero, as every date-time, time of day and duration
    // is: half a millisecond is 00:00:00.001, and minus half a millisecond -00:00:00.001.
    static double Milliseconds(double days) => Math.Round(days * MillisecondsPerDay, MidpointRounding.AwayFromZero);
    static string DateText(DateTime dt) => dt.ToString("yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.InvariantCulture).TrimEnd('0').TrimEnd('.');
    static readonly DateTime OleEpoch = new(1899, 12, 30), Epoch1900 = new(1899, 12, 31), Epoch1904 = new(1904, 1, 1);
    // The date-time text of a whole number of milliseconds from serial 0, from the first day of the date system to its last.
    // Before 1 March 1900, Excel's serials are one more than OLE Automation dates: Excel's day 60 is 29 February 1900, which
    // never existed. Excel shows that date, and so does the text; DateTime cannot hold it. The day is the one the value rounds
    // to, so a value just below day 60 or 61 belongs to the next day.
    static string SerialDateText(long ms, bool date1904) {
        const long perDay = 86_400_000;
        if (date1904) return DateText(Epoch1904.AddTicks(ms * TimeSpan.TicksPerMillisecond));
        long day = ms / perDay;
        if (day == 60) return LeapDay1900 + DateText(new DateTime(1900, 3, 1).AddTicks((ms - 60 * perDay) * TimeSpan.TicksPerMillisecond)).Substring(10);
        return DateText((day < 60 ? Epoch1900 : OleEpoch).AddTicks(ms * TimeSpan.TicksPerMillisecond));
    }
    // A duration or time of day in .NET's "c" form, [-][d.]hh:mm:ss[.fffffff], rounded to the millisecond as date-times are
    // (TimeSpan.FromDays truncates to the 100 ns tick below, so 14:30 would read 14:29:59.9999999), and made from whole ticks, so
    // that a long duration keeps its exact milliseconds. Null beyond TimeSpan's range.
    static string DurationText(double days) {
        double ms = Milliseconds(days);
        return Math.Abs(ms) <= TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerMillisecond ? ClockText((long)ms) : null;
    }
    static string ClockText(long ms) => new TimeSpan(ms * TimeSpan.TicksPerMillisecond).ToString("c", CultureInfo.InvariantCulture);
    // 9999-12-31 is the last day of either date system: serial 2,958,465 in the 1900 system and 2,957,003 in the 1904 system.
    const double LastDay1900 = 2_958_465, LastDay1904 = 2_957_003;
    static double LastDay(bool date1904) => date1904 ? LastDay1904 : LastDay1900;
    // A duration of more days than the last day's serial, of either sign, is a number (RULES 3.9), judged on the value itself:
    // 2958465.25 and -3000000 in [h]:mm:ss are numbers, and 2958465 is 71003160:00:00. Duration text the grid holds beyond it is
    // saved as its text, so that it reopens as it was written.
    static bool DurationBeyondLastDay(double days, bool date1904) => Math.Abs(days) > LastDay(date1904);
    // An ISO 8601 cell (t="d", as SheetJS and openpyxl write): the clock time as written, with a trailing Z or an offset read as
    // UTC, never moved into this Mac's time zone, and rounded to the millisecond, half away from zero, as every other date-time is.
    // A time with no date is a time of day, as a number below one day in a time format is: it is below one day, and only then
    // rounded, so 23:59:59.9996 is 1.00:00:00. Text that is no date stays text.
    static readonly Regex IsoTimeOnly = new(@"^\s*T?[0-9]{1,2}:[0-9]{2}", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    static void IsoDateText(string value, out byte kind, out string text) {
        if (!DateTime.TryParse(value.Trim(), CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal | DateTimeStyles.NoCurrentDateDefault, out var date)) {
            kind = 2; text = value; return;
        }
        const long half = TimeSpan.TicksPerMillisecond / 2;
        if (IsoTimeOnly.IsMatch(value)) { kind = 4; text = ClockText((date.TimeOfDay.Ticks + half) / TimeSpan.TicksPerMillisecond); return; }
        long ticks = (date.Ticks + half) / TimeSpan.TicksPerMillisecond * TimeSpan.TicksPerMillisecond;
        kind = 3; text = DateText(ticks <= DateTime.MaxValue.Ticks ? new DateTime(ticks) : date);
    }
    // The serial number of date-time text as the grid holds it, in the workbook's date system (the inverse of TryDateTimeText).
    // The clock time is the one written, never moved by this Mac's time zone (R's date-times end in Z). 1900-02-29 is Excel's
    // day 60 in the 1900 system. False when the text is no date, or a date before the first day of the date system (serial 0:
    // 1899-12-31, which Excel shows as 1900-01-00, or 1904-01-01), which Excel cannot show as a date: such text is saved as
    // text rather than as a negative number or a failed save, so that it reopens as it was written.
    static bool TryDateSerial(string text, bool date1904, out double serial) {
        bool leapDay = !date1904 && text.StartsWith(LeapDay1900, StringComparison.Ordinal);
        serial = 0;
        if (!DateTime.TryParse(leapDay ? "1900-03-01" + text.Substring(LeapDay1900.Length) : text, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date)) return false;
        // Whole days are taken off before the division: 4.52 less 1 would not be the number nearest to 3.52.
        double ms = Milliseconds(date.ToOADate()) - (date1904 ? 1462 : leapDay || date.ToOADate() < 61 ? 1 : 0) * MillisecondsPerDay;
        serial = ms / MillisecondsPerDay;
        return ms >= (date1904 ? 0 : MillisecondsPerDay);
    }
    // Duration text as the grid holds it: .NET's "c" form, [-][d.]hh:mm:ss[.fffffff], or hours past 23 with no day count
    // (26:00:00), which TimeSpan.Parse reads as 26 days. False for any other text, which is then saved as text.
    static readonly Regex Duration = new(@"^(-)?(?:([0-9]+)\.)?([0-9]+):([0-5][0-9]):([0-5][0-9])(?:\.([0-9]{1,7}))?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    internal static bool TryDuration(string text, out TimeSpan span) {
        span = default;
        var m = Duration.Match(text);
        long days = 0, hours, fraction = 0;
        if (!m.Success || m.Groups[2].Success && !long.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out days)
            || !long.TryParse(m.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out hours) || m.Groups[2].Success && hours > 23) return false;
        if (m.Groups[6].Success) fraction = long.Parse(m.Groups[6].Value.PadRight(7, '0'), CultureInfo.InvariantCulture);
        try {
            long ticks = checked((((days * 24 + hours) * 60 + int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture)) * 60 + int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture)) * TimeSpan.TicksPerSecond + fraction);
            span = new TimeSpan(m.Groups[1].Success ? -ticks : ticks);
            return true;
        } catch (OverflowException) { return false; }
    }
    // Shared formulas are stored once; dependants shift the relative references of the master. Only addresses move. What only looks
    // like one stays as it is: text ("Q1"), a worksheet's name with or without apostrophes ('Q1'!A1, Jan:Mar!B2), a table's column
    // (Sales[Q1]), the function LOG10, and names such as Q1.total, Größe1 or YES2, which lies beyond the last column.
    public static string ShiftFormula(string formula, int dRow, int dCol) {
        if (dRow == 0 && dCol == 0) return formula;
        var result = new StringBuilder(formula.Length + 8);
        for (int i = 0, end; i < formula.Length; i = end) {
            string moved = null;
            if (formula[i] is '"' or '\'') end = AfterQuotes(formula, i);
            else if (formula[i] == '[') end = AfterBrackets(formula, i);
            else if ((end = AfterWord(formula, i)) == i) end = i + 1;
            else {
                char next = end < formula.Length ? formula[end] : '\0';
                int last = next == ':' ? AfterWord(formula, end + 1) : 0;
                if (last > end + 1 && (last == formula.Length || formula[last] is not ('!' or '(')))
                    moved = ShiftLines(formula.AsSpan(i, end - i), formula.AsSpan(end + 1, last - end - 1), dRow, dCol);
                if (moved != null) end = last;
                else if (next != '!' && !(next == '(' && formula.AsSpan(i, end - i).Equals("LOG10", StringComparison.OrdinalIgnoreCase)))
                    moved = ShiftCell(formula.AsSpan(i, end - i), dRow, dCol);
            }
            if (moved != null) result.Append(moved); else result.Append(formula, i, end - i);
        }
        return result.ToString();
    }
    // A formula without the spaces and zeros that other programs may leave inside a reference (SUM(A : A), Data !A1, @ A1, A01). Excel
    // and the formula engine read them, but ShiftFormula and the parser that rewrites formulas for a save would see names in them.
    static string PlainSpelling(string formula) {
        if (Plain(formula)) return formula;
        var plain = new StringBuilder(formula.Length);
        bool joins = false;     // the sign before belongs to what follows it
        char before = '\0';
        for (int i = 0, end; i < formula.Length; i = end) {
            char c = formula[i];
            if (char.IsWhiteSpace(c)) {
                for (end = i + 1; end < formula.Length && char.IsWhiteSpace(formula[end]);) end++;
                if (joins || end < formula.Length && formula[end] is ':' or '!') continue;
                if (formula.AsSpan(i, end - i).ContainsAnyExcept(" \r\n")) plain.Append(' '); else plain.Append(formula, i, end - i);   // a no-break space or a tab would be part of a name there
                continue;
            }
            if (c is '"' or '\'') end = AfterQuotes(formula, i);
            else if (c == '[') end = AfterBrackets(formula, i);
            else if (c == '#' && i + 1 < formula.Length && char.IsAsciiLetter(formula[i + 1])) {   // the ! of #REF! joins nothing
                for (end = i + 1; end < formula.Length && (char.IsAsciiLetterOrDigit(formula[end]) || formula[end] is '/' or '_');) end++;
                if (end < formula.Length && formula[end] is '!' or '?') end++;
            }
            else end = Math.Max(i + 1, AfterWord(formula, i));
            int zeros = ZerosAt(formula.AsSpan(i, end - i), out int count);
            if (count > 0 && Address(formula, end, number: zeros == 0 && before is not (':' or '$'))) plain.Append(formula, i, zeros).Append(formula, i + zeros + count, end - i - zeros - count);
            else plain.Append(formula, i, end - i);
            joins = end == i + 1 && c is ':' or '!' or '@' or '$';
            before = c;
        }
        return plain.ToString();
    }
    static bool Plain(string formula) {
        for (int i = 0; i < formula.Length; i++) {
            if (char.IsWhiteSpace(formula[i])) return false;
            if (formula[i] == '0' && i + 1 < formula.Length && char.IsAsciiDigit(formula[i + 1]) && (i == 0 || !char.IsAsciiDigit(formula[i - 1]) && formula[i - 1] != '.')) return false;
        }
        return true;
    }
    // The zeros before the row's number in A01, $A$01 or 01.
    static int ZerosAt(ReadOnlySpan<char> word, out int count) {
        int i = count = 0;
        if (i < word.Length && word[i] == '$') i++;
        for (int first = i; i < word.Length && char.IsAsciiLetter(word[i]) && i < first + 3;) i++;
        if (i > 0 && i < word.Length && word[i] == '$' && word[i - 1] != '$') i++;
        while (i + count < word.Length && word[i + count] == '0') count++;
        if (i + count == word.Length || word[(i + count)..].ContainsAnyExceptInRange('0', '9')) count = 0;
        return i;
    }
    // Whether the word that ends here is an address, or the row of one: not the name of a worksheet (Q01!A1, Q01:Q03!A1), a function
    // or a table, nor a number by itself.
    static bool Address(string formula, int end, bool number) {
        int Next(int at) { while (at < formula.Length && char.IsWhiteSpace(formula[at])) at++; return at; }
        char At(int at) => at < formula.Length ? formula[at] : '\0';
        if (At(end = Next(end)) == ':') return At(Next(AfterWord(formula, Next(end + 1)))) != '!';
        return !number && At(end) is not ('!' or '(' or '[');
    }
    // The same for that parser. It takes an @ for a part of the worksheet's name after it, and refuses one before an argument of a
    // function. Excel's own form in a file is _xlfn.SINGLE(Data!A1).
    static string ForParser(string formula, bool keepSpaces = false) {
        if (!keepSpaces) formula = PlainSpelling(formula);
        if (!formula.Contains('@')) return formula;
        var text = new StringBuilder(formula.Length + 16);
        for (int i = 0, end; i < formula.Length; i = end) {
            char c = formula[i];
            if (c is '"' or '\'') end = AfterQuotes(formula, i);
            else if (c == '[') end = AfterBrackets(formula, i);
            else if (c != '@') end = Math.Max(i + 1, AfterWord(formula, i));
            else {
                int from = i + 1;
                while (from < formula.Length && (formula[from] == '@' || char.IsWhiteSpace(formula[from]))) from++;
                if ((end = AfterReference(formula, from)) > 0) { text.Append("_xlfn.SINGLE(").Append(formula, from, end - from).Append(')'); continue; }
                if (keepSpaces) { text.Append(formula, i, from - i); end = from; continue; }
                int name = AfterWord(formula, end = from);
                text.Append('@');
                if (name > from && name < formula.Length && formula[name] == '!') text.Append('\'').Append(formula, from, (end = name) - from).Append('\'');
                continue;
            }
            text.Append(formula, i, end - i);
        }
        return text.ToString();
    }
    // The end of a reference or a name, with its worksheet: A1, Data!A1:B2, 'Two words'!A:B, rate. 0 where there is none, or where
    // there is more to it: a call, a range to somewhere else, the cells it shares with another range.
    static int AfterReference(string formula, int i) {
        char At(int at) => at < formula.Length ? formula[at] : '\0';
        int Next(int at) { while (char.IsWhiteSpace(At(at))) at++; return at; }
        bool quoted = At(i) == '\'';
        int end = quoted ? AfterQuotes(formula, i) : AfterWord(formula, i), from = i;
        if (At(end) == '!') end = AfterWord(formula, from = Next(end + 1)); else if (quoted) return 0;
        if (end == from) return 0;
        int colon = Next(end);
        if (At(colon) == ':') { end = AfterWord(formula, from = Next(colon + 1)); if (end == from) return 0; }
        if (At(end) == '#') end++;
        for (from = end; char.IsWhiteSpace(At(from));) from++;
        return At(from) is '(' or '!' or ':' or '[' or '@' or '#' or '\'' or '"' || from > end && AfterWord(formula, from) > from ? 0 : end;
    }
    // The end of the text or name that begins with a quotation mark or an apostrophe here. The mark doubled is part of it.
    static int AfterQuotes(string formula, int i) {
        char mark = formula[i++];
        while (i < formula.Length)
            if (formula[i++] == mark) { if (i < formula.Length && formula[i] == mark) i++; else break; }
        return i;
    }
    // The end of [1] or [[#This Row],[Dose '[mg']]]. An apostrophe takes the meaning from the character after it.
    static int AfterBrackets(string formula, int i) {
        for (int depth = 0; i < formula.Length;) {
            char c = formula[i++];
            if (c == '\'') i++;
            else if (c == '[') depth++;
            else if (c == ']' && --depth == 0) break;
        }
        return Math.Min(i, formula.Length);
    }
    // The end of the run of characters that a name, a number or an address may have.
    static int AfterWord(string formula, int i) {
        while (i < formula.Length && (formula[i] > 127 ? !char.IsWhiteSpace(formula[i]) : char.IsAsciiLetterOrDigit(formula[i]) || formula[i] is '_' or '.' or '\\' or '?' or '$')) i++;
        return i;
    }
    // Reads A1, a whole column (row 0) or a whole row (column 0), each with or without dollar signs, as far as the worksheet reaches.
    static bool ReadAddress(ReadOnlySpan<char> word, out bool heldCol, out int col, out bool heldRow, out int row) {
        int i = 0; heldRow = false; col = row = 0;
        if (heldCol = word[0] == '$') i++;
        int first = i;
        for (; i < word.Length && char.IsAsciiLetter(word[i]); i++) col = col * 26 + (word[i] | 32) - 'a' + 1;
        int letters = i - first;
        if (letters == 0) (heldRow, heldCol) = (heldCol, false);
        else if (i < word.Length && word[i] == '$') { heldRow = true; i++; }
        first = i;
        for (; i < word.Length && char.IsAsciiDigit(word[i]); i++) row = row * 10 + word[i] - '0';
        int digits = i - first;
        return i == word.Length && letters <= 3 && digits <= 7 && (digits == 0 ? letters > 0 && !heldRow : row is > 0 and <= MaxRows) && col <= MaxCols;
    }
    // The address moved: null when the word is none. Past the last column or row it goes on from the first, as Excel reads the formulas
    // that cells share (measured in Excel for Windows 16.0.20625, 29 December 2026) and as Relocation writes them (WorkbookRuleSplit.cs).
    // Each corner of a range goes round by itself: XFC1:XFD1 one column on is XFD1:A1, the whole row.
    static string ShiftCell(ReadOnlySpan<char> word, int dRow, int dCol) {
        if (!ReadAddress(word, out bool heldCol, out int col, out bool heldRow, out int row) || col == 0 || row == 0) return null;
        if (!heldCol) col = Relocation.On(col + dCol, MaxCols);
        if (!heldRow) row = Relocation.On(row + dRow, MaxRows);
        return (heldCol ? "$" : "") + ColumnName(col) + (heldRow ? "$" : "") + row.ToString(CultureInfo.InvariantCulture);
    }
    // Whole columns (A:C) or whole rows (1:3) moved: null when the two words are not such a range.
    static string ShiftLines(ReadOnlySpan<char> from, ReadOnlySpan<char> to, int dRow, int dCol) {
        if (!ReadAddress(from, out bool heldCol1, out int col1, out bool heldRow1, out int row1) || !ReadAddress(to, out bool heldCol2, out int col2, out bool heldRow2, out int row2)) return null;
        bool columns = row1 == 0 && row2 == 0;
        if (!columns && (col1 != 0 || col2 != 0)) return null;
        string Line(bool held, int n) {
            if (!held) n = columns ? Relocation.On(n + dCol, MaxCols) : Relocation.On(n + dRow, MaxRows);
            return (held ? "$" : "") + (columns ? ColumnName(n) : n.ToString(CultureInfo.InvariantCulture));
        }
        return Line(columns ? heldCol1 : heldRow1, columns ? col1 : row1) + ":" + Line(columns ? heldCol2 : heldRow2, columns ? col2 : row2);
    }

    // ---- Save ------------------------------------------------------------------------
    static object Save(Request request) {
        if (!string.Equals(System.IO.Path.GetExtension(request.Path), ".xlsx", StringComparison.OrdinalIgnoreCase)) throw new Exception("Save the workbook with an .xlsx extension.");
        // What the save may replace is settled as its name is accepted, as Sources/FileReplacement.swift does (ChosenName): the app
        // sends Existing and Chosen, found as its save panel closed; without them, the engine looks now, before the workbook is
        // produced. A name that was free then is only ever added (pull request 77's second review), and a file is replaced only
        // while it is the version that was there (Windows 5.4.8).
        var chosen = ChosenName.For(request);
        TestPause("accepted");
        string source = null; long originalCells = 0; bool originalHasFormulas = false;
        if (!string.IsNullOrEmpty(request.Id)) {
            if (dataCopies.TryGetValue(request.Id, out var importedPath)) {
                if (string.Equals(Path.GetFullPath(request.Path), importedPath, StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Save the imported data under a new name to keep the original workbook intact.");
            } else {
                if (!originals.TryGetValue(request.Id, out var original) || !File.Exists(original.path)) throw new Exception("The source workbook is no longer open.");
                source = original.path; originalCells = original.cells; originalHasFormulas = original.hasFormulas;
            }
        }
        List<SheetData> sheets;
        if (request.Snapshot != null) { using var stream = File.OpenRead(request.Snapshot); sheets = ReadSnapshot(stream); }
        else sheets = (request.Sheets ?? new()).Select(p => FromCells(p.Name, p.Cells ?? new())).ToList();
        if (sheets.Count == 0) throw new Exception("There are no worksheets to save.");
        foreach (var sheet in sheets) sheet.ArrayRanges = ArrayRanges(request.Holds, sheet.Name);
        foreach (var sheet in sheets) foreach (var col in sheet.Columns.Values) foreach (var r in col.Rows) {
            if (r < 0 || r >= MaxRows || col.Col < 0 || col.Col >= MaxCols) throw new Exception("Cell is outside Excel's worksheet dimensions.");
        }
        var settings = request.WorksheetEdits;
        // Formulas typed after rows, columns or worksheets changed, or before, come as they read now: the changes are made to the
        // file first (TransformWorkbook), and the formulas are then written where they stand.
        int authored = ValidateFormulaEdits(sheets, source == null ? null : originals[request.Id].names, settings,
            source == null ? null : originals[request.Id].calculation.Names);
        var destination = Path.GetFullPath(request.Path);
        // Keep all intermediate bytes behind an owner-only directory, on the same volume for atomic replacement.
        var parent = Path.GetDirectoryName(destination);
        if (!Directory.Exists(parent)) throw new DirectoryNotFoundException("The workbook destination folder was not found.");
        var staging = Path.Combine(parent, ".statsdirect-save-" + Guid.NewGuid().ToString("N"));
        var temporary = Path.Combine(staging, "workbook.xlsx");
        int uncached = authored - sheets.Sum(s => s.Columns.Values.Sum(c => c.Authored?.Values.Count(f => f.Length == 0) ?? 0));
        string several = null;
        int sheetCount = sheets.Count; bool recalculated = authored == 0;
        var inserts = (request.Inserts ?? new()).Where(i => i.Inserts != null && i.Inserts.Count > 0).ToList();
        if (settings != null && !settings.Select(e => e.Name).SequenceEqual(sheets.Select(s => s.Name)))
            throw new Exception("The saved worksheets do not match the open workbook.");
        bool tabs = source != null && TabsChanged(originals[request.Id].names, settings);
        if (source != null) CheckWorksheetLocks(originals[request.Id].locks, sheets, settings, inserts);
        if (authored > 0 && source != null && originals[request.Id].calculation.Incomplete)
            throw new InvalidDataException("This workbook needs Excel to resolve all its references.");
        var filters = source == null ? null : originals[request.Id].filters;
        CheckFilters(settings, filters);
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(staging);
        else Directory.CreateDirectory(staging, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var opened = source;
        try {
            if (OperatingSystem.IsMacOS()) CheckStaging(staging, destination, opened);
            if (source == null) { using var stream = File.Create(temporary); WriteWorkbook(stream, sheets); }   // a new workbook already holds the cells where the grid put them
            else {
                long edits = sheets.Sum(s => s.Columns.Values.Sum(c => (long)c.Rows.Count));
                if (edits > 0 || settings?.Any(e => e.LayoutChanged) == true) source = WithStyles(source, staging);
                bool shifts = inserts.Count > 0 || settings?.Any(e => e.Shifts?.Count > 0) == true;
                // The results Excel saved hold while every cell keeps its value and its place, by the rule of the page (Grid/workbook.mjs,
                // resultsChanged). Some functions can also read metadata, including via defined names.
                var state = originals[request.Id];
                bool hold = authored == 0 && !shifts && !sheets.Where((_, i) => settings == null || settings[i].SourceName != null).Any(s => s.Columns.Values.Any(c => c.Rows.Count > 0)) &&
                    !(tabs && state.inputs.Tabs) &&
                    !(state.inputs.Format && settings?.Any(e => e.SourceName != null &&
                        (e.Styles?.Count > 0 || e.Widths?.Count > 0 || e.Settings?.FontName != null || e.Settings?.FontSize != null ||
                        (e.HiddenSpans != null && !Intervals(e.HiddenSpans, true).SequenceEqual(Intervals(state.hidden.GetValueOrDefault(e.SourceName) ?? new(), true))))) == true) &&
                    !(state.inputs.HiddenRows && settings?.Any(e => e.HiddenSpans != null && e.SourceName != null &&
                        !Intervals(e.HiddenSpans, false).SequenceEqual(Intervals(state.hidden.GetValueOrDefault(e.SourceName) ?? new(), false))) == true);
                if (tabs || shifts) {
                    source = TransformWorkbook(source, staging, settings, tabs, inserts, sheets, hold, out bool lost);
                    hold &= !lost;
                }
                if (edits == 0 && hold) {
                    CopyContents(source, temporary);
                    recalculated = false;
                } else {
                    bool patched = false;
                    if (authored == 0 && settings == null && filters.Count == 0 && !request.Stream && !originalHasFormulas && edits + originalCells <= ClosedXmlCells && !NeedsExcelCalculation(source)) {
                        CopyContents(source, temporary);
                        patched = PatchWithClosedXml(temporary, source, sheets);
                    }
                    if (!patched) { uncached += PatchStreaming(source, temporary, sheets, hold, authored > 0, request.Holds); recalculated = false; }
                }
                sheetCount = CountSheets(temporary);
            }
            if (settings?.Any(e => e.LayoutChanged) == true) {
                var layout = Path.Combine(staging, "layout.xlsx");
                WriteWorksheetLayouts(temporary, layout, settings);
                File.Move(layout, temporary, true);
            }
            // The normal copy/patch paths preserve custom parts. InsertWorkbookColumns has already
            // shifted defined names. An explicit replacement uses the grid's final coordinates.
            if (request.GraphicalModels is JsonElement models)
                WriteGraphicalModels(temporary, models, request.GraphicalAnchors);
            if (opened != null) SpellWorkbook(temporary, Path.Combine(staging, "spelling.xlsx"), originals[request.Id].calculation);
            CheckTabNames(temporary);
            if (opened != null && originals[request.Id].calculation.HasRates) several = SeveralRates(temporary);
            several ??= request.SeveralRates;
            if (OperatingSystem.IsMacOS()) InstallWorkbook(temporary, opened, destination, chosen);
            else {
                if (!OperatingSystem.IsWindows()) SetSavedWorkbookPermissions(temporary, opened, destination);
                File.Move(temporary, destination, true);
            }
        } finally {
            // A failure to remove the staging folder must not hide the outcome of the save; its staged copy carries no list that
            // would stop it being deleted (InstallWorkbook).
            try { Directory.Delete(staging, recursive: true); } catch (Exception) when (Directory.Exists(staging)) { }
        }
        return new { ok = true, path = request.Path, sheets = sheetCount, uncachedFormulas = uncached, recalculated, severalRates = several };
    }
    static int CountSheets(string path) { using var zip = ZipFile.OpenRead(path); return new Package(zip, true).Sheets.Count; }

    // Streaming writer for a new workbook: inline strings, no shared string table, one style
    // for dates and one for text, the first row frozen and twenty-character columns.
    static void WriteWorkbook(Stream output, List<SheetData> sheets) {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, true);
        bool spills = BindDynamicMetadata(sheets, () => 1);
        var settings = PartSettings();
        void Part(string name, Action<XmlWriter> body) {
            using var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
            using var w = XmlWriter.Create(stream, settings); w.WriteStartDocument(true); body(w); w.WriteEndDocument();
        }
        Part("[Content_Types].xml", w => {
            w.WriteStartElement("Types", "http://schemas.openxmlformats.org/package/2006/content-types");
            w.WriteStartElement("Default"); w.WriteAttributeString("Extension", "rels"); w.WriteAttributeString("ContentType", "application/vnd.openxmlformats-package.relationships+xml"); w.WriteEndElement();
            w.WriteStartElement("Default"); w.WriteAttributeString("Extension", "xml"); w.WriteAttributeString("ContentType", "application/xml"); w.WriteEndElement();
            w.WriteStartElement("Override"); w.WriteAttributeString("PartName", "/xl/workbook.xml"); w.WriteAttributeString("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"); w.WriteEndElement();
            w.WriteStartElement("Override"); w.WriteAttributeString("PartName", "/xl/styles.xml"); w.WriteAttributeString("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"); w.WriteEndElement();
            if (spills) DynamicType(XNamespace.Get("http://schemas.openxmlformats.org/package/2006/content-types")).WriteTo(w);
            for (int i = 0; i < sheets.Count; i++) { w.WriteStartElement("Override"); w.WriteAttributeString("PartName", $"/xl/worksheets/sheet{i + 1}.xml"); w.WriteAttributeString("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"); w.WriteEndElement(); }
            w.WriteEndElement();
        });
        Part("_rels/.rels", w => {
            w.WriteStartElement("Relationships", PackageRel.NamespaceName);
            w.WriteStartElement("Relationship"); w.WriteAttributeString("Id", "rId1"); w.WriteAttributeString("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"); w.WriteAttributeString("Target", "xl/workbook.xml"); w.WriteEndElement();
            w.WriteEndElement();
        });
        Part("xl/workbook.xml", w => {
            w.WriteStartElement("workbook", MainNs); w.WriteAttributeString("xmlns", "r", null, Rel.NamespaceName);
            w.WriteStartElement("sheets");
            var names = SheetNames(sheets);
            for (int i = 0; i < sheets.Count; i++) { w.WriteStartElement("sheet"); w.WriteAttributeString("name", names[i]); w.WriteAttributeString("sheetId", (i + 1).ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("id", Rel.NamespaceName, $"rId{i + 1}"); w.WriteEndElement(); }
            w.WriteEndElement();
            w.WriteStartElement("calcPr"); w.WriteAttributeString("calcId", "191029"); w.WriteAttributeString("fullCalcOnLoad", "1"); w.WriteEndElement();
            w.WriteEndElement();
        });
        Part("xl/_rels/workbook.xml.rels", w => {
            w.WriteStartElement("Relationships", PackageRel.NamespaceName);
            for (int i = 0; i < sheets.Count; i++) { w.WriteStartElement("Relationship"); w.WriteAttributeString("Id", $"rId{i + 1}"); w.WriteAttributeString("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"); w.WriteAttributeString("Target", $"worksheets/sheet{i + 1}.xml"); w.WriteEndElement(); }
            w.WriteStartElement("Relationship"); w.WriteAttributeString("Id", $"rId{sheets.Count + 1}"); w.WriteAttributeString("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"); w.WriteAttributeString("Target", "styles.xml"); w.WriteEndElement();
            if (spills) DynamicLink("rIdStatsDirectArrays").WriteTo(w);
            w.WriteEndElement();
        });
        if (spills) Part("xl/metadata.xml", w => NewDynamicMetadata().WriteTo(w));
        Part("xl/styles.xml", w => WriteStyles(w));
        for (int i = 0; i < sheets.Count; i++) Part($"xl/worksheets/sheet{i + 1}.xml", w => WriteSheet(w, sheets[i], true));
    }
    const int DateStyle = 1, TextStyle = 2, DurationStyle = 3;
    static void WriteStyles(XmlWriter w) {
        w.WriteStartElement("styleSheet", MainNs);
        w.WriteStartElement("numFmts"); w.WriteAttributeString("count", "1");
        w.WriteStartElement("numFmt"); w.WriteAttributeString("numFmtId", "164"); w.WriteAttributeString("formatCode", "yyyy-mm-dd hh:mm:ss"); w.WriteEndElement();
        w.WriteEndElement();
        w.WriteStartElement("fonts"); w.WriteAttributeString("count", "1"); w.WriteStartElement("font"); w.WriteStartElement("sz"); w.WriteAttributeString("val", "11"); w.WriteEndElement(); w.WriteStartElement("name"); w.WriteAttributeString("val", "Calibri"); w.WriteEndElement(); w.WriteEndElement(); w.WriteEndElement();
        w.WriteStartElement("fills"); w.WriteAttributeString("count", "2");
        w.WriteStartElement("fill"); w.WriteStartElement("patternFill"); w.WriteAttributeString("patternType", "none"); w.WriteEndElement(); w.WriteEndElement();
        w.WriteStartElement("fill"); w.WriteStartElement("patternFill"); w.WriteAttributeString("patternType", "gray125"); w.WriteEndElement(); w.WriteEndElement();
        w.WriteEndElement();
        w.WriteStartElement("borders"); w.WriteAttributeString("count", "1"); w.WriteStartElement("border"); w.WriteStartElement("left"); w.WriteEndElement(); w.WriteStartElement("right"); w.WriteEndElement(); w.WriteStartElement("top"); w.WriteEndElement(); w.WriteStartElement("bottom"); w.WriteEndElement(); w.WriteStartElement("diagonal"); w.WriteEndElement(); w.WriteEndElement(); w.WriteEndElement();
        w.WriteStartElement("cellStyleXfs"); w.WriteAttributeString("count", "1"); w.WriteStartElement("xf"); w.WriteAttributeString("numFmtId", "0"); w.WriteAttributeString("fontId", "0"); w.WriteAttributeString("fillId", "0"); w.WriteAttributeString("borderId", "0"); w.WriteEndElement(); w.WriteEndElement();
        w.WriteStartElement("cellXfs"); w.WriteAttributeString("count", "4");
        foreach (var fmt in new[] { "0", "164", "49", "46" }) { w.WriteStartElement("xf"); w.WriteAttributeString("numFmtId", fmt); w.WriteAttributeString("fontId", "0"); w.WriteAttributeString("fillId", "0"); w.WriteAttributeString("borderId", "0"); w.WriteAttributeString("xfId", "0"); if (fmt != "0") w.WriteAttributeString("applyNumberFormat", "1"); w.WriteEndElement(); }
        w.WriteEndElement();
        w.WriteStartElement("cellStyles"); w.WriteAttributeString("count", "1"); w.WriteStartElement("cellStyle"); w.WriteAttributeString("name", "Normal"); w.WriteAttributeString("xfId", "0"); w.WriteAttributeString("builtinId", "0"); w.WriteEndElement(); w.WriteEndElement();
        w.WriteEndElement();
    }
    static string SheetName(string name, int index) {
        var clean = new string((name ?? "").Where(c => "[]:*?/\\".IndexOf(c) < 0 && !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length == 0) clean = "Sheet " + (index + 1);
        return clean.Length > 31 ? clean.Substring(0, 31) : clean;
    }
    // Excel requires worksheet names to be unique ignoring case.
    static List<string> SheetNames(List<SheetData> sheets) {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var names = new List<string>();
        for (int i = 0; i < sheets.Count; i++) {
            var name = SheetName(sheets[i].Name, i);
            for (int n = 2; !used.Add(name); n++) { var suffix = " (" + n.ToString(CultureInfo.InvariantCulture) + ")"; var stem = SheetName(sheets[i].Name, i); name = (stem.Length + suffix.Length > 31 ? stem.Substring(0, 31 - suffix.Length) : stem) + suffix; }
            names.Add(name);
        }
        return names;
    }
    // Row-major view over the per-column cells of a sheet (rows and columns ascending).
    static IEnumerable<(int row, List<(int col, ColumnData data, int i)> cells)> RowsOf(SheetData sheet) {
        var cursors = sheet.Columns.Values.Select(c => (data: c, order: Enumerable.Range(0, c.Rows.Count).OrderBy(i => c.Rows[i]).ToArray(), at: 0)).ToArray();
        while (true) {
            int row = int.MaxValue;
            foreach (var cur in cursors) if (cur.at < cur.order.Length) row = Math.Min(row, cur.data.Rows[cur.order[cur.at]]);
            if (row == int.MaxValue) yield break;
            var cells = new List<(int, ColumnData, int)>();
            for (int k = 0; k < cursors.Length; k++) {
                ref var cur = ref cursors[k];
                while (cur.at < cur.order.Length && cur.data.Rows[cur.order[cur.at]] == row) { cells.Add((cur.data.Col, cur.data, cur.order[cur.at])); cur.at++; }
            }
            yield return (row, cells);
        }
    }
    // "held": what the page says of the formula that is written here, as in CopyCell. A formula that is written again (typed anew,
    // or the head of an array that has given up a cell) can still be the one whose result the user has to settle.
    static void WriteCellValue(XmlWriter w, ColumnData col, int i, string existingStyle, bool newWorkbook, bool date1904, bool recalc = false, int held = 0, SheetData sheet = null) {
        byte kind = col.Kinds[i]; string text = col.TextAt(i);
        string style = existingStyle;
        if (newWorkbook && kind == 3 && style == null) style = DateStyle.ToString(CultureInfo.InvariantCulture);
        if (newWorkbook && kind == 4 && style == null) style = DurationStyle.ToString(CultureInfo.InvariantCulture);
        if (newWorkbook && kind == 2 && style == null && LooksNumeric(text)) style = TextStyle.ToString(CultureInfo.InvariantCulture);
        if (style != null) w.WriteAttributeString("s", style);
        if (col.AuthoredAt(i) is { Length: > 0 } formula) {
            bool spill = col.Dynamic?.Contains(i) == true;
            if (spill) w.WriteAttributeString("cm", col.DynamicMetadata.ToString(CultureInfo.InvariantCulture));
            if (held > 0 && (held & 1) != 0) w.WriteComment(SpillRecheck);
            if (held > 0 && (held & 2) != 0) w.WriteComment(HeldResult);
            w.WriteStartElement("f", MainNs);
            if (spill) {
                w.WriteAttributeString("t", "array");
                w.WriteAttributeString("ref", ArrayReference(sheet, col.Rows[i], col.Col));
            }
            if (recalc) w.WriteAttributeString("ca", "1");
            w.WriteString(formula); w.WriteEndElement(); return;
        }
        switch (kind) {
            case 0: return;
            case 1: w.WriteElementString("v", MainNs, RoundTripNumber.Text(col.Nums[i])); return;
            case 5: w.WriteAttributeString("t", "b"); w.WriteElementString("v", MainNs, string.Equals(text, "TRUE", StringComparison.OrdinalIgnoreCase) ? "1" : "0"); return;
            case 6: w.WriteAttributeString("t", "e"); w.WriteElementString("v", MainNs, Escape(text)); return;
            case 3 or 4 when col.HasSerial(i): w.WriteElementString("v", MainNs, RoundTripNumber.Text(col.Nums[i])); return;
            // Date and duration text that Excel cannot hold as a number is saved as the text (default).
            case 3 when TryDateSerial(text, date1904, out var serial): w.WriteElementString("v", MainNs, RoundTripNumber.Text(serial)); return;
            case 4 when TryDuration(text, out var span) && !DurationBeyondLastDay(span.TotalDays, date1904): w.WriteElementString("v", MainNs, RoundTripNumber.Text(span.TotalDays)); return;
            default:
                w.WriteAttributeString("t", "inlineStr");
                w.WriteStartElement("is", MainNs); w.WriteStartElement("t", MainNs);
                if (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]))) w.WriteAttributeString("xml", "space", null, "preserve");
                w.WriteString(Escape(text)); w.WriteEndElement(); w.WriteEndElement(); return;
        }
    }
    static bool LooksNumeric(string text) => text.Length > 0 && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    static void WriteSheet(XmlWriter w, SheetData sheet, bool newWorkbook) {
        w.WriteStartElement("worksheet", MainNs); w.WriteAttributeString("xmlns", "r", null, Rel.NamespaceName);
        int lastRow = 0, lastCol = 0;
        foreach (var col in sheet.Columns.Values) { lastCol = Math.Max(lastCol, col.Col + 1); if (col.Rows.Count > 0) lastRow = Math.Max(lastRow, col.Rows.Max() + 1); }
        w.WriteStartElement("dimension"); w.WriteAttributeString("ref", lastRow == 0 ? "A1" : "A1:" + ColumnName(lastCol) + lastRow.ToString(CultureInfo.InvariantCulture)); w.WriteEndElement();
        w.WriteStartElement("sheetViews"); w.WriteStartElement("sheetView"); w.WriteAttributeString("workbookViewId", "0");
        w.WriteStartElement("pane"); w.WriteAttributeString("ySplit", "1"); w.WriteAttributeString("topLeftCell", "A2"); w.WriteAttributeString("activePane", "bottomLeft"); w.WriteAttributeString("state", "frozen"); w.WriteEndElement();
        w.WriteEndElement(); w.WriteEndElement();
        w.WriteStartElement("sheetFormatPr"); w.WriteAttributeString("defaultRowHeight", "15"); w.WriteEndElement();
        w.WriteStartElement("cols"); w.WriteStartElement("col"); w.WriteAttributeString("min", "1"); w.WriteAttributeString("max", Math.Max(1, lastCol).ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("width", "20"); w.WriteAttributeString("customWidth", "1"); w.WriteEndElement(); w.WriteEndElement();
        w.WriteStartElement("sheetData");
        foreach (var (row, cells) in RowsOf(sheet)) {
            if (cells.All(c => !c.data.HasOutput(c.i))) continue;
            w.WriteStartElement("row"); w.WriteAttributeString("r", (row + 1).ToString(CultureInfo.InvariantCulture));
            foreach (var (col, data, i) in cells) {
                if (!data.HasOutput(i)) continue;
                w.WriteStartElement("c"); w.WriteAttributeString("r", ColumnName(col + 1) + (row + 1).ToString(CultureInfo.InvariantCulture));
                WriteCellValue(w, data, i, null, newWorkbook, false, sheet: sheet); w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteEndElement();
    }

    // ---- Patch an opened workbook through ClosedXML (small workbooks) ------------------
    // Preserve the source package's styles, rich text and other worksheet features.
    // ClosedXML rewrites some inherited fonts on a full save of StatsDirect's test.xlsx.
    // Existing workbooks therefore receive cell patches, rather than a package rebuild.
    // False when ClosedXML cannot load the workbook, as with a NaN or 1e999 cell value written by another program.
    // The streaming patcher then saves the workbook.
    static bool PatchWithClosedXml(string temporary, string source, List<SheetData> sheets) {
        XLWorkbook loaded;
        try { loaded = new XLWorkbook(source); } catch (ArgumentException) { return false; }
        using var workbook = loaded;
        var patches = new List<Patch>();
        foreach (var data in sheets) {
            if (!workbook.Worksheets.Contains(data.Name)) throw new Exception("The worksheet no longer exists in this workbook.");
            var sheet = workbook.Worksheet(data.Name);
            var cells = Cells(data).ToList();
            foreach (var edit in cells) {
                var cell = sheet.Cell(edit.Row + 1, edit.Col + 1);
                if (cell.HasFormula) throw new Exception($"{sheet.Name}!{cell.Address} holds a formula that StatsDirect cannot change. Undo the change to this cell, then save.");
                // A date goes in as its serial number, as WriteCellValue writes it, so 1900-02-29 (Excel's day 60) needs no DateTime.
                cell.Value = edit.Kind switch {
                    "blank" => Blank.Value,
                    "number" => double.Parse(edit.Text, NumberStyles.Float, CultureInfo.InvariantCulture),
                    "boolean" => bool.Parse(edit.Text),
                    "datetime" or "timespan" when edit.Number is double stored => stored,
                    "datetime" => TryDateSerial(edit.Text, workbook.Use1904DateSystem, out var serial) ? (XLCellValue)serial : edit.Text,
                    "timespan" => TryDuration(edit.Text, out var span) && !DurationBeyondLastDay(span.TotalDays, workbook.Use1904DateSystem) ? (XLCellValue)span : edit.Text,
                    _ => XLCellValue.FromObject(edit.Text ?? "", CultureInfo.InvariantCulture)
                };
                if (edit.Kind == "datetime" && cell.Style.NumberFormat.NumberFormatId == 0) cell.Style.DateFormat.Format = "yyyy-mm-dd hh:mm:ss";
            }
            patches.Add(new Patch(data.Name, cells));
        }
        PatchOriginal(temporary, workbook, patches);
        return true;
    }

    static void PatchOriginal(string path, XLWorkbook workbook, List<Patch> patches) {
        XNamespace s = S, rel = Rel, packageRel = PackageRel;
        using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
        XDocument Read(string name) { using var stream = Entry(zip, name).Open(); return XDocument.Load(stream); }
        void Write(string name, XDocument doc) {
            Entry(zip, name)?.Delete();
            using var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open(); SavePart(doc, stream);
        }
        var bookXml = Read("xl/workbook.xml");
        var relationships = Read("xl/_rels/workbook.xml.rels").Root.Elements(packageRel + "Relationship")
            .ToDictionary(e => (string)e.Attribute("Id"), e => (string)e.Attribute("Target"));
        var cellStyles = CellStyles.Open(zip);
        foreach (var sheetInfo in bookXml.Root.Element(s + "sheets").Elements(s + "sheet")) {
            var name = (string)sheetInfo.Attribute("name");
            if (!workbook.Worksheets.TryGetWorksheet(name, out var sheet)) continue;
            var edits = patches.FirstOrDefault(p => p.Name == name)?.Cells ?? new List<Cell>();
            if (edits.Count == 0) continue;
            var target = relationships[(string)sheetInfo.Attribute(rel + "id")];
            var entry = ResolveTarget(target);
            var xml = Read(entry); var data = xml.Root.Element(s + "sheetData");
            var rows = new Dictionary<int, XElement>(); var cells = new Dictionary<(int, int), XElement>();
            int rowNumber = 0;
            foreach (var row in data.Elements(s + "row")) {
                rowNumber = (int?)row.Attribute("r") ?? rowNumber + 1;
                rows[rowNumber] = row; row.SetAttributeValue("r", rowNumber);
                int col = 0;
                foreach (var cell in row.Elements(s + "c")) {
                    var address = (string)cell.Attribute("r");
                    if (address == null) col++;
                    else { col = 0; foreach (char ch in address.TakeWhile(char.IsLetter)) col = col * 26 + char.ToUpperInvariant(ch) - 'A' + 1; }
                    cells[(rowNumber, col)] = cell;
                    cell.SetAttributeValue("r", sheet.Cell(rowNumber, col).Address.ToStringRelative());
                }
            }
            XElement Find(int r, int c) {
                if (cells.TryGetValue((r,c), out var existing)) return existing;
                if (!rows.TryGetValue(r, out var row)) {
                    row = new XElement(s + "row", new XAttribute("r", r));
                    var next = rows.Where(p => p.Key > r).OrderBy(p => p.Key).FirstOrDefault().Value;
                    if (next != null) next.AddBeforeSelf(row); else data.Add(row);
                    rows[r] = row;
                }
                var cell = new XElement(s + "c", new XAttribute("r", sheet.Cell(r,c).Address.ToStringRelative()));
                var nextCell = cells.Where(p => p.Key.Item1 == r && p.Key.Item2 > c).OrderBy(p => p.Key.Item2).FirstOrDefault().Value;
                if (nextCell != null) nextCell.AddBeforeSelf(cell); else row.Add(cell);
                cells[(r,c)] = cell; return cell;
            }
            void SetValue(XElement xmlCell, XLCellValue value) {
                xmlCell.Element(s + "v")?.Remove(); xmlCell.Element(s + "is")?.Remove(); xmlCell.Attribute("t")?.Remove();
                string text;
                switch (value.Type) {
                    case XLDataType.Blank: return;
                    case XLDataType.Text:
                        xmlCell.SetAttributeValue("t", "inlineStr");
                        xmlCell.Add(new XElement(s + "is", new XElement(s + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), Escape(value.GetText()))));
                        return;
                    case XLDataType.Boolean: xmlCell.SetAttributeValue("t", "b"); text = value.GetBoolean() ? "1" : "0"; break;
                    case XLDataType.Error: xmlCell.SetAttributeValue("t", "e"); text = value.ToString(CultureInfo.InvariantCulture); break;
                    case XLDataType.DateTime:
                        double ms = Milliseconds(value.GetDateTime().ToOADate());
                        ms -= (workbook.Use1904DateSystem ? 1462 : ms < 61 * MillisecondsPerDay ? 1 : 0) * MillisecondsPerDay;     // before the division, as in TryDateSerial
                        text = RoundTripNumber.Text(ms / MillisecondsPerDay); break;
                    case XLDataType.TimeSpan: text = RoundTripNumber.Text(value.GetTimeSpan().TotalDays); break;
                    default: text = RoundTripNumber.Text(value.GetNumber()); break;
                }
                xmlCell.Add(new XElement(s + "v", text));
            }
            foreach (var edit in edits) {
                var xmlCell = Find(edit.Row+1, edit.Col+1);
                SetValue(xmlCell, edit.Kind == "text" ? (XLCellValue)edit.Text : sheet.Cell(edit.Row+1, edit.Col+1).Value);
                byte kind = edit.Kind switch { "number" => 1, "datetime" => 3, "timespan" => 4, _ => 0 };
                if (cellStyles != null && kind != 0 && xmlCell.Attribute("t") == null && (string)xmlCell.Element(s + "v") is string stored)
                    xmlCell.SetAttributeValue("s", cellStyles.For((string)xmlCell.Attribute("s"), kind, double.Parse(stored, CultureInfo.InvariantCulture), workbook.Use1904DateSystem));
            }
            var dimension = xml.Root.Element(s + "dimension");
            if (dimension != null && edits.Count > 0 && cells.Count > 0) {
                int lastRow = cells.Keys.Max(k => k.Item1), lastCol = cells.Keys.Max(k => k.Item2);
                dimension.SetAttributeValue("ref", "A1:" + sheet.Cell(lastRow, lastCol).Address.ToStringRelative());
            }
            Write(entry, xml);
        }
        cellStyles?.Update(Write);
        var calc = bookXml.Root.Element(s + "calcPr");
        if (calc == null) { calc = new XElement(s + "calcPr"); bookXml.Root.Add(calc); }
        RequestExcelRecalculation(calc);
        Write("xl/workbook.xml", bookXml);
    }

    // Discard invalid caches and ask Excel for a full calculation, preserving the
    // owner's Manual or Automatic Except for Data Tables calculation preference.
    static void RequestExcelRecalculation(XElement calc) {
        if (calc.Attribute("calcMode") == null) calc.SetAttributeValue("calcMode", "auto");
        calc.SetAttributeValue("fullCalcOnLoad", "1");
        calc.SetAttributeValue("forceFullCalc", "1");
    }

    // ---- Patch an opened workbook by streaming (large workbooks) -----------------------
    // Each worksheet part is copied through an XmlReader/XmlWriter pair, merging the edited
    // cells in place. Cached formula results are removed and Excel recalculates on load,
    // because this path never evaluates formulas; the count is reported to the caller.
    // Result regions are read before any cells are patched: an array/spill or data-table child has no <f> of its own,
    // and can be absent from the XML altogether. The lookup keeps rectangles compact, caching merged row spans only
    // for columns actually visited while saving.
    static List<FormulaRegion> ReadFormulaResultRegions(ZipArchiveEntry entry, out bool requiresExcel, List<FormulaRegion> mergedChildren = null,
                                                       List<FormulaRegion> mergedAreas = null, Package package = null, int appendedCm = 0,
                                                       HashSet<(int row,int col)> failedSpills = null) {
        var regions = new List<FormulaRegion>();
        // Children come after their top-left owner in worksheet order. Track
        // only rectangles crossing the current row, never individual results
        // or a list of every error. CheckArrayOwnership rejects any overlap
        // before the writer uses this evidence.
        var active = new SortedSet<(int first, int index)>();
        var ends = new PriorityQueue<(int first, int index), int>();
        int row = 0, col = 0;
        requiresExcel = false;
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream);
        int sheetDataDepth = -1;
        bool inRow = false, inCell = false;
        string owner = null;
        while (reader.Read()) {
            if (reader.NodeType == XmlNodeType.EndElement && sheetDataDepth >= 0 && reader.Depth == sheetDataDepth) {
                sheetDataDepth = -1; inRow = false; inCell = false;
            }
            if (reader.NodeType != XmlNodeType.Element) continue;
            if (reader.LocalName == "extLst") requiresExcel = true;
            if (reader.Depth == 2 && reader.LocalName == "mergeCell" && reader.NamespaceURI == MainNs) {
                // The upper-left cell owns the value. Excel discards values
                // written to another cell in that rectangle. Use the guarded
                // streaming patcher for these sheets even when they are small.
                requiresExcel = true;
                if (mergedChildren == null) continue;
                var area = FormulaResultRegion(reader.GetAttribute("ref"));
                if (area != null) mergedAreas?.Add(area);
                if (area == null) mergedChildren.Add(new(0, MaxRows - 1, 0, MaxCols - 1));
                else {
                    if (area.FirstColumn < area.LastColumn)
                        mergedChildren.Add(new(area.FirstRow, area.FirstRow, area.FirstColumn + 1, area.LastColumn));
                    if (area.FirstRow < area.LastRow)
                        mergedChildren.Add(area with { FirstRow = area.FirstRow + 1 });
                }
                continue;
            }
            if (reader.Depth == 1 && reader.LocalName == "sheetData" && reader.NamespaceURI == MainNs) {
                sheetDataDepth = reader.IsEmptyElement ? -1 : reader.Depth;
                continue;
            }
            if (sheetDataDepth < 0) continue;
            if (reader.Depth == sheetDataDepth + 1) {
                inRow = reader.LocalName == "row" && reader.NamespaceURI == MainNs;
                inCell = false;
                if (inRow && failedSpills != null) {
                    row = int.TryParse(reader.GetAttribute("r"), NumberStyles.None, CultureInfo.InvariantCulture, out int rn) ? rn : row + 1;
                    col = 0;
                    while (ends.TryPeek(out var done, out int last) && last < row) {
                        active.Remove(done);
                        ends.Dequeue();
                    }
                }
                continue;
            }
            if (reader.Depth == sheetDataDepth + 2) {
                inCell = inRow && reader.LocalName == "c" && reader.NamespaceURI == MainNs;
                bool dynamicCell = inCell && package != null && reader.GetAttribute("cm") != null && package.DynamicCell(reader);
                owner = dynamicCell ? reader.GetAttribute("r") : null;
                if (inCell && (active.Count > 0 || owner != null)) {
                    col = reader.GetAttribute("r") is string address ? ParseAddress(address).col : col + 1;
                    if (active.Count > 0 && col > 0 && reader.GetAttribute("t") == "e") {
                        var hit = active.GetViewBetween((1, 0), (col, int.MaxValue)).Max;
                        if (hit.first > 0) {
                            var a = regions[hit.index];
                            if (col <= a.LastColumn + 1) failedSpills.Add((a.FirstRow, a.FirstColumn));
                        }
                    }
                }
                // Do not let an invalid cm in the original sheet suddenly become
                // a dynamic owner just because we added that index for new cells.
                if (inCell && appendedCm > 0 && int.TryParse(reader.GetAttribute("cm"), NumberStyles.None,
                    CultureInfo.InvariantCulture, out int old) && old == appendedCm) throw InvalidArrayMetadata();
                continue;
            }
            if (reader.Depth != sheetDataDepth + 3 || !inCell || reader.LocalName != "f" || reader.NamespaceURI != MainNs
                || reader.GetAttribute("t") is not ("array" or "dataTable")) continue;
            requiresExcel = true;
            var region = FormulaResultRegion(reader.GetAttribute("ref"));
            if (region != null) {
                if (owner != null && DynamicFormula(reader, region.FirstRow, region.FirstColumn)
                    && ParseAddress(owner) == (region.FirstRow+1, region.FirstColumn+1)) {
                    region = region with { ArrayKind = "dynamic", RecalculatesChildren = RecalculatesChildren(reader) };
                    if (failedSpills != null && (region.LastRow > region.FirstRow || region.LastColumn > region.FirstColumn)) {
                        var span = (region.FirstColumn + 1, regions.Count);
                        active.Add(span);
                        ends.Enqueue(span, region.LastRow + 1);
                    }
                }
                regions.Add(region);
            } else if (package != null) throw InvalidArrayMetadata();
        }
        return regions;
    }
    static Func<int, int, bool> RegionCoverage(List<FormulaRegion> regions) {
        if (regions.Count == 0) return (_, _) => false;
        var columns = new Dictionary<int, List<(int first, int last)>>();
        bool Contains(int row, int column) {
            if (!columns.TryGetValue(column, out var spans)) {
                spans = new List<(int first, int last)>();
                foreach (var region in regions.Where(r => r.FirstColumn <= column && column <= r.LastColumn).OrderBy(r => r.FirstRow)) {
                    if (spans.Count > 0 && region.FirstRow <= spans[^1].last + 1)
                        spans[^1] = (spans[^1].first, Math.Max(spans[^1].last, region.LastRow));
                    else spans.Add((region.FirstRow, region.LastRow));
                }
                columns[column] = spans;
            }
            int first = 0, last = spans.Count - 1;
            while (first <= last) {
                int middle = first + (last - first) / 2;
                if (row < spans[middle].first) last = middle - 1;
                else if (row > spans[middle].last) first = middle + 1;
                else return true;
            }
            return false;
        }
        return Contains;
    }
    // The worksheet cell, the table column and structured references must agree on a
    // heading. Patching the cell alone leaves Excel to undo the edit or repair the file.
    // Check final coordinates after any table expansion has named the new fields.
    static void CheckTableHeadings(ZipArchive source, SheetInfo info, SheetData sheet) {
        foreach (var (type, part) in PartRelations(source, info.Entry)) {
            if (!type.EndsWith("/table", StringComparison.OrdinalIgnoreCase)) continue;
            var table = ReadXml(source, part).Root;
            var region = FormulaResultRegion((string)table.Attribute("ref"));
            foreach (var changes in sheet.Columns.Values) {
                if (changes.Authored == null) continue;
                if (region == null || changes.Col >= region.FirstColumn && changes.Col <= region.LastColumn &&
                    changes.Authored.Keys.Any(i => changes.Rows[i] >= region.FirstRow && changes.Rows[i] <= region.LastRow))
                    throw new Exception("Enter formulas outside Excel tables.");
            }
            if ((int?)table.Attribute("headerRowCount") == 0) continue;
            var fields = table.Element(S+"tableColumns")?.Elements(S+"tableColumn").ToList();
            if (region == null || fields == null || fields.Count != region.LastColumn - region.FirstColumn + 1)
                throw new Exception("An Excel table has inconsistent column definitions. Check it in Excel before saving.");
            for (int i = 0; i < fields.Count; i++) {
                int col = region.FirstColumn + i;
                if (!sheet.Columns.TryGetValue(col, out var changes)) continue;
                int at = changes.Rows.IndexOf(region.FirstRow);
                if (at < 0) continue;
                if (changes.Kinds[at] != 2 || changes.TextAt(at) != Unescape((string)fields[i].Attribute("name") ?? ""))
                    throw new Exception($"{info.Name}!{ColumnName(col + 1)}{region.FirstRow + 1} is an Excel table heading. Undo the heading change and save, then rename that column in Excel.");
            }
        }
    }

    // With hold, the edits are all on new worksheets and the saved results of the others stay.
    // The page's holds for one worksheet as a lookup by (row, column): 1 an unexplained saved error, 2 a disagreement with the file.
    static Dictionary<(int row, int col), int> HeldCells(IEnumerable<SheetHolds> holds) {
        var cells = new Dictionary<(int row, int col), int>();
        void Add(List<int[]> list, int bit) {
            foreach (var cell in list ?? new()) {
                if (cell?.Length != 2 || cell[0] < 0 || cell[0] >= MaxCols || cell[1] < 0 || cell[1] >= MaxRows) throw new Exception("A held formula result is outside the worksheet.");
                var key = (cell[1], cell[0]);
                cells[key] = cells.GetValueOrDefault(key) | bit;
            }
        }
        foreach (var h in holds) { Add(h.Errors, 1); Add(h.Results, 2); }
        return cells;
    }
    // The ranges that the page's dynamic arrays fill, as it sends them with a save. A file whose arrays name ranges that share a cell is one
    // that Excel does not open: then none is named here, and each array has its own cell alone.
    static Dictionary<(int row, int col), (int rows, int cols)> ArrayRanges(List<SheetHolds> holds, string name) {
        var ranges = new Dictionary<(int row, int col), (int rows, int cols)>();
        var areas = new List<FormulaRegion>();
        foreach (var a in holds?.Where(h => h?.Name == name).SelectMany(h => h.Arrays ?? new()) ?? Enumerable.Empty<int[]>()) {
            if (a?.Length != 4 || a[0] < 0 || a[1] < 0 || a[2] < 1 || a[3] < 1 || a[0] > MaxCols - a[2] || a[1] > MaxRows - a[3]) throw new Exception("An array formula's range is outside the worksheet.");
            if (!ranges.TryAdd((a[1], a[0]), (a[3], a[2]))) return new();
            areas.Add(new FormulaRegion(a[1], a[1] + a[3] - 1, a[0], a[0] + a[2] - 1, "dynamic"));
        }
        return AreApart(areas) ? ranges : new();
    }
    static string ArrayReference(SheetData sheet, int row, int col) {
        string at(int r, int c) => ColumnName(c + 1) + (r + 1).ToString(CultureInfo.InvariantCulture);
        return sheet?.ArrayRanges?.TryGetValue((row, col), out var size) == true ? at(row, col) + ":" + at(row + size.rows - 1, col + size.cols - 1) : at(row, col);
    }
    static int PatchStreaming(string sourcePath, string targetPath, List<SheetData> sheets, bool hold = false, bool authoring = false, List<SheetHolds> holds = null) {
        var edits = sheets.ToDictionary(s => s.Name, s => s);
        // With holds from the page a marker follows what the session knows. Without them it follows the source file, as before.
        var held = holds?.Where(h => h?.Name != null).GroupBy(h => h.Name).ToDictionary(g => g.Key, g => HeldCells(g));
        int uncached = 0;
        using var source = ZipFile.OpenRead(sourcePath);
        var package = new Package(source, true, saving: true);
        foreach (var name in edits.Keys) if (!package.Sheets.Any(s => s.Name == name)) throw new Exception("The worksheet no longer exists in this workbook.");
        var replaced = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        var cellStyles = sheets.Any(s => s.Columns.Count > 0) ? CellStyles.Open(source) : null;
        if (!hold) {
            var book = ReadXml(source, "xl/workbook.xml");
            var calc = book.Root.Element(S + "calcPr");
            if (calc == null) { calc = new XElement(S + "calcPr"); book.Root.Add(calc); }
            RequestExcelRecalculation(calc);
            replaced["xl/workbook.xml"] = book;
        }
        var removed = authoring ? RemoveFormulaChain(source, replaced) : null;
        int appendedCm = 0;
        BindDynamicMetadata(sheets, () => {
            int cm = EnsureDynamicMetadata(source, replaced, out bool appended);
            if (appended) appendedCm = cm;
            return cm;
        });
        var sheetParts = package.Sheets.ToDictionary(s => s.Entry, s => s, StringComparer.OrdinalIgnoreCase);
        using var output = new ZipArchive(File.Create(targetPath), ZipArchiveMode.Create, false);
        foreach (var entry in source.Entries) {
            if (entry.FullName.EndsWith("/") || cellStyles?.Is(entry) == true || removed?.Contains(entry.FullName) == true) continue;
            var target = output.CreateEntry(entry.FullName, CompressionLevel.Optimal);
            using var into = target.Open();
            if (replaced.TryGetValue(entry.FullName, out var doc)) { SavePart(doc, into); continue; }
            using var from = entry.Open();
            if (sheetParts.TryGetValue(entry.FullName, out var info)) {
                edits.TryGetValue(info.Name, out var sheet);
                if (hold && !(sheet?.Columns.Count > 0)) { from.CopyTo(into); continue; }
                if (sheet?.Columns.Count > 0) CheckTableHeadings(source, info, sheet);
                var merged = sheet?.Columns.Count > 0 ? new List<FormulaRegion>() : null;
                var fullMerges = authoring && merged != null ? new List<FormulaRegion>() : null;
                var failedSpills = new HashSet<(int row,int col)>();
                var regions = ReadFormulaResultRegions(entry, out _, merged, fullMerges, package, appendedCm, failedSpills);
                if (fullMerges?.Count > 0) {
                    var member = RegionCoverage(fullMerges);
                    foreach (var col in sheet.Columns.Values)
                        if (col.Authored?.Keys.Any(i => member(col.Rows[i], col.Col)) == true)
                            throw new Exception("Enter formulas outside merged cells.");
                }
                if (merged?.Count > 0) {
                    var child = RegionCoverage(merged);
                    foreach (var col in sheet.Columns.Values) {
                        for (int i = 0; i < col.Rows.Count; i++) {
                            if (col.HasOutput(i) && child(col.Rows[i], col.Col))
                                throw new Exception($"{sheet.Name}!{ColumnName(col.Col+1)}{col.Rows[i]+1} is inside a merged range. Use its upper-left cell or unmerge in Excel.");
                        }
                    }
                }
                StreamSheet(from, into, sheet, info.Name, cellStyles, package.Date1904, regions, ref uncached, package, failedSpills,
                            held == null ? null : held.GetValueOrDefault(info.Name) ?? new());
            } else from.CopyTo(into);
        }
        foreach (var (path, document) in replaced.Where(r => Entry(source, r.Key) == null)) {
            using var into = output.CreateEntry(path, CompressionLevel.Optimal).Open();
            SavePart(document, into);
        }
        cellStyles?.CopyTo(output, source);
        return uncached;
    }
    static XDocument ReadXml(ZipArchive zip, string name) { var entry = Entry(zip, name) ?? throw new Exception("The workbook is missing " + name + "."); using var stream = entry.Open(); return XDocument.Load(stream); }
    // Always protect formula result areas. The reader advances exactly once per node:
    // XmlWriter.WriteNode leaves it on the node after the one copied, so nothing reads again
    // after it, and whitespace between rows and cells is dropped rather than copied.
    static void StreamSheet(Stream input, Stream output, SheetData sheet, string sheetName, CellStyles cellStyles, bool date1904,
                            List<FormulaRegion> regions, ref int uncached, Package package, HashSet<(int row,int col)> failedSpills,
                            Dictionary<(int row, int col), int> held = null) {
        var pending = sheet == null ? new List<(int row, List<(int col, ColumnData data, int i)> cells)>() : RowsOf(sheet).ToList();
        CheckArrayOwnership(regions);
        // The ranges that the page's arrays fill leave the file's other arrays and data tables alone, or none is named (ArrayRanges).
        if (sheet?.ArrayRanges?.Count > 0 && !AreApart(regions.Where(r => r.ArrayKind != "dynamic")
                .Concat(sheet.ArrayRanges.Select(a => new FormulaRegion(a.Key.row, a.Key.row + a.Value.rows - 1, a.Key.col, a.Key.col + a.Value.cols - 1, "dynamic"))).ToList()))
            sheet.ArrayRanges = null;
        var formulaResult = RegionCoverage(regions);
        var released = new HashSet<(int row,int col)>();
        foreach (var (row, cells) in pending) foreach (var (col, data, i) in cells)
            if ((data.AuthoredAt(i) != null || data.Kept?.Contains(i) == true) && formulaResult(row,col)) released.Add((row,col));
        // Reusing a former child is allowed only when the same batch replaces
        // or clears its verified owner. Always invalidate the original extent.
        var readOnly = released.Count == 0 ? formulaResult : RegionCoverage(regions
            .Where(r => r.ArrayKind != "dynamic" || !released.Contains((r.FirstRow,r.FirstColumn))).ToList());
        var spills = regions.Where(r => r.ArrayKind == "dynamic").ToList();
        var dynamicResult = spills.Count == regions.Count ? formulaResult : RegionCoverage(spills);
        var owners = spills.Select(r => (r.FirstRow,r.FirstColumn)).ToHashSet();
        var recalculates = RegionCoverage(spills.Where(r => r.RecalculatesChildren).ToList());
        foreach (var (row, cells) in pending) foreach (var (col, data, i) in cells) {
            if (data.Kept?.Contains(i) == true && !owners.Contains((row, col))) throw InvalidArrayMetadata();
            if (readOnly(row, col))
                throw new Exception($"{sheetName}!{ColumnName(col + 1)}{row + 1} belongs to a formula that StatsDirect cannot change. Undo the change to this cell, then save.");
        }
        int pendingAt = 0, uncachedHere = 0;
        using var reader = XmlReader.Create(input, new XmlReaderSettings { IgnoreWhitespace = false });
        using var writer = XmlWriter.Create(output, PartSettings());
        string styleFor(ColumnData data, int i, string existing) => cellStyles == null ? existing : cellStyles.For(existing, data, i, date1904);
        void WriteNewCell(int row, int col, ColumnData data, int i) {
            if (!data.HasOutput(i)) return;
            writer.WriteStartElement("c", MainNs); writer.WriteAttributeString("r", ColumnName(col + 1) + (row + 1).ToString(CultureInfo.InvariantCulture));
            WriteCellValue(writer, data, i, styleFor(data, i, null), false, date1904, held: held?.GetValueOrDefault((row, col)) ?? 0, sheet: sheet); writer.WriteEndElement();
        }
        void WriteNewRow(int row, List<(int col, ColumnData data, int i)> cells) {
            if (cells.All(c => !c.data.HasOutput(c.i))) return;
            writer.WriteStartElement("row", MainNs); writer.WriteAttributeString("r", (row + 1).ToString(CultureInfo.InvariantCulture));
            foreach (var (col, data, i) in cells) WriteNewCell(row, col, data, i);
            writer.WriteEndElement();
        }
        bool IsWhitespace() => reader.NodeType == XmlNodeType.Whitespace || reader.NodeType == XmlNodeType.SignificantWhitespace;
        // Copies the <row> the reader is on, merging its edits; leaves the reader on the row's end tag (or on the empty element).
        void CopyRow(int rowNumber, List<(int col, ColumnData data, int i)> rowEdits) {
            bool rowEmpty = reader.IsEmptyElement; bool hadRowNumber = false;
            writer.WriteStartElement(reader.Prefix, "row", MainNs);
            if (reader.MoveToFirstAttribute()) {
                do {
                    if (reader.NamespaceURI.Length == 0 && reader.LocalName == "r") { hadRowNumber = true; writer.WriteAttributeString("r", rowNumber.ToString(CultureInfo.InvariantCulture)); }
                    else if (reader.NamespaceURI.Length == 0 && reader.LocalName == "spans" && rowEdits != null) { }
                    else writer.WriteAttributeString(reader.Prefix, reader.LocalName, reader.NamespaceURI, reader.Value);
                } while (reader.MoveToNextAttribute());
                reader.MoveToElement();
            }
            if (!hadRowNumber) writer.WriteAttributeString("r", rowNumber.ToString(CultureInfo.InvariantCulture));
            int editAt = 0, colNumber = 0;
            if (!rowEmpty) {
                int rowDepth = reader.Depth;
                bool inner = reader.Read();
                while (inner && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == rowDepth)) {
                    if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "c" && reader.NamespaceURI == MainNs) {
                        var address = reader.GetAttribute("r");
                        if (address != null) { var (_, c) = ParseAddress(address); colNumber = c; } else colNumber++;
                        if (rowEdits != null) while (editAt < rowEdits.Count && rowEdits[editAt].col + 1 < colNumber) { WriteNewCell(rowNumber - 1, rowEdits[editAt].col, rowEdits[editAt].data, rowEdits[editAt].i); editAt++; }
                        var edit = rowEdits != null && editAt < rowEdits.Count && rowEdits[editAt].col + 1 == colNumber ? rowEdits[editAt++] : default;
                        if (edit.data?.Kept?.Contains(edit.i) == true) edit = default;
                        bool result = formulaResult(rowNumber - 1, colNumber - 1);
                        bool spill = result && dynamicResult(rowNumber - 1, colNumber - 1);
                        CopyCell(reader, writer, rowNumber, colNumber, sheet, edit.data, edit.i, styleFor, date1904,
                                 result, ref uncachedHere, sheetName, package, spill, recalculates,
                                 spill && owners.Remove((rowNumber - 1, colNumber - 1)),
                                 spill && failedSpills.Contains((rowNumber - 1, colNumber - 1)),
                                 held == null ? -1 : held.GetValueOrDefault((rowNumber - 1, colNumber - 1)));
                        inner = reader.Read();
                    } else if (IsWhitespace()) inner = reader.Read();
                    else { writer.WriteNode(reader, false); inner = !reader.EOF; }
                }
            }
            if (rowEdits != null) for (; editAt < rowEdits.Count; editAt++) WriteNewCell(rowNumber - 1, rowEdits[editAt].col, rowEdits[editAt].data, rowEdits[editAt].i);
            writer.WriteEndElement();
        }
        bool more = reader.Read();
        while (more) {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "sheetData" && reader.NamespaceURI == MainNs) {
                bool empty = reader.IsEmptyElement;
                writer.WriteStartElement(reader.Prefix, "sheetData", MainNs); writer.WriteAttributes(reader, false);
                int rowNumber = 0;
                if (!empty) {
                    int depth = reader.Depth;
                    more = reader.Read();
                    while (more && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)) {
                        if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "row" && reader.NamespaceURI == MainNs) {
                            rowNumber = int.TryParse(reader.GetAttribute("r"), NumberStyles.None, CultureInfo.InvariantCulture, out var rn) ? rn : rowNumber + 1;
                            while (pendingAt < pending.Count && pending[pendingAt].row + 1 < rowNumber) { WriteNewRow(pending[pendingAt].row, pending[pendingAt].cells); pendingAt++; }
                            var rowEdits = pendingAt < pending.Count && pending[pendingAt].row + 1 == rowNumber ? pending[pendingAt++].cells : null;
                            CopyRow(rowNumber, rowEdits);
                            more = reader.Read();
                        } else if (IsWhitespace()) more = reader.Read();
                        else { writer.WriteNode(reader, false); more = !reader.EOF; }
                    }
                }
                for (; pendingAt < pending.Count; pendingAt++) WriteNewRow(pending[pendingAt].row, pending[pendingAt].cells);
                writer.WriteEndElement();
                more = reader.Read();
                continue;
            }
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "dimension" && reader.NamespaceURI == MainNs && sheet != null) {
                writer.WriteStartElement(reader.Prefix, "dimension", MainNs);
                int editRow = 0, editCol = 0;
                foreach (var col in sheet.Columns.Values) { editCol = Math.Max(editCol, col.Col + 1); if (col.Rows.Count > 0) editRow = Math.Max(editRow, col.Rows.Max() + 1); }
                var existing = reader.GetAttribute("ref") ?? "A1"; var end = existing.Contains(':') ? existing.Substring(existing.IndexOf(':') + 1) : existing;
                var (er, ec) = ParseAddress(end);
                writer.WriteAttributeString("ref", "A1:" + ColumnName(Math.Max(ec, editCol)) + Math.Max(er, editRow).ToString(CultureInfo.InvariantCulture));
                if (!reader.IsEmptyElement) { int d = reader.Depth; while (reader.Read() && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == d)) { } }
                writer.WriteEndElement();
                more = reader.Read();
                continue;
            }
            CopyNode(reader, writer);
            more = reader.Read();
        }
        if (owners.Count != 0) throw InvalidArrayMetadata();
        uncached += uncachedHere;
    }
    static void CopyNode(XmlReader reader, XmlWriter writer) {
        switch (reader.NodeType) {
            case XmlNodeType.Element:
                writer.WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                writer.WriteAttributes(reader, true);
                if (reader.IsEmptyElement) writer.WriteEndElement();
                break;
            case XmlNodeType.EndElement: writer.WriteFullEndElement(); break;
            case XmlNodeType.XmlDeclaration: writer.WriteStartDocument(); break;
            case XmlNodeType.ProcessingInstruction: writer.WriteProcessingInstruction(reader.Name, reader.Value); break;
            case XmlNodeType.Text: writer.WriteString(reader.Value); break;
            case XmlNodeType.Whitespace: case XmlNodeType.SignificantWhitespace: writer.WriteWhitespace(reader.Value); break;
            case XmlNodeType.CDATA: writer.WriteCData(reader.Value); break;
            case XmlNodeType.Comment: writer.WriteComment(reader.Value); break;
            case XmlNodeType.EntityReference: writer.WriteEntityRef(reader.Name); break;
            case XmlNodeType.DocumentType: writer.WriteDocType(reader.Name, reader.GetAttribute("PUBLIC"), reader.GetAttribute("SYSTEM"), reader.Value); break;
        }
    }
    // Copy one <c> element. With an edit, the value is replaced (style kept). Formula cells
    // lose their cached value. Revalidate the existing formula and its ownership
    // in the source, independently of the formula inventory provided to the UI.
    static void CopyCell(XmlReader reader, XmlWriter writer, int rowNumber, int colNumber, SheetData sheet, ColumnData edit, int editIndex,
                         Func<ColumnData, int, string, string> styleFor, bool date1904, bool formulaResult, ref int uncached, string sheetName,
                         Package package, bool dynamicResult, Func<int,int,bool> recalculates, bool dynamicOwner, bool failedChild, int held = -1) {
        bool empty = reader.IsEmptyElement;
        var attributes = new List<(string prefix, string name, string ns, string value)>();
        if (reader.MoveToFirstAttribute()) { do attributes.Add((reader.Prefix, reader.LocalName, reader.NamespaceURI, reader.Value)); while (reader.MoveToNextAttribute()); reader.MoveToElement(); }
        bool replacing = edit?.AuthoredAt(editIndex) != null;
        bool nameError = package.SingleNameError && MacNameErrorCell(reader);
        bool richError = dynamicResult && package.RichError(reader);
        bool dynamicCell = dynamicOwner && package.DynamicCell(reader);
        bool marker = dynamicResult && !dynamicOwner && PossibleRecalcChild(reader, package);
        bool special = replacing && attributes.Any(a => a.name == "cm" && (!dynamicCell || a.ns != "") ||
                                                      a.name == "vm" && (!(nameError || richError) || a.ns != ""));
        bool recalc = false, dynamicFormula = false, scalarFormula = false, recheck = false, disputed = false;
        // Read the children first so a formula is known before writing.
        var children = new List<(string name, List<(string prefix, string name, string ns, string value)> attrs, string text, string innerXml)>();
        if (!empty) {
            int depth = reader.Depth;
            reader.Read();
            while (!reader.EOF && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)) {
                if (reader.NodeType == XmlNodeType.Comment && reader.Value == SpillRecheck) recheck = true;
                if (reader.NodeType == XmlNodeType.Comment && reader.Value == HeldResult) disputed = true;
                if (reader.NodeType != XmlNodeType.Element) { reader.Read(); continue; }
                var attrs = new List<(string, string, string, string)>();
                if (reader.MoveToFirstAttribute()) { do attrs.Add((reader.Prefix, reader.LocalName, reader.NamespaceURI, reader.Value)); while (reader.MoveToNextAttribute()); reader.MoveToElement(); }
                string name = reader.LocalName;
                if (marker) marker = RecalcChildElement(reader, children.Count);
                if (name == "f") {
                    dynamicFormula = dynamicCell && DynamicFormula(reader, rowNumber-1, colNumber-1);
                    recalc = ScalarRecalcFlag(reader) || dynamicFormula && reader.GetAttribute("ca") is "1" or "true";
                    scalarFormula = !formulaResult && reader.NamespaceURI == MainNs && (attrs.Count == 0 || recalc);
                }
                if (nameError && reader.NamespaceURI != MainNs) nameError = false;
                if (replacing && (reader.NamespaceURI != MainNs || name == "f" && attrs.Count != 0 && !recalc && !dynamicFormula || name is not ("v" or "f" or "is"))) special = true;
                if (name == "v" || name == "f") children.Add((name, attrs, reader.ReadElementContentAsString(), null));
                // ReadOuterXml writes a carriage return in text (read from &#xD;) as a raw character, which a reader would turn
                // into a line feed: it is written back as a reference, so an untouched label keeps it (reliability audit A7).
                else children.Add((name, attrs, null, KeepReturns(reader.ReadOuterXml())));
            }
        }
        if (marker && children.Count == 2 && !recheck && !disputed && recalculates(rowNumber-1, colNumber-1) &&
            (children[1].text.Length > 0 || attributes.Any(a => a.name == "t" && a.value == "str"))) {
            children.RemoveAt(0);  // discard the marker with the cache, even if the spill shrinks or is cleared
            recalc = false;
        }
        bool hasFormula = children.Any(c => c.name == "f");
        if (nameError) {
            nameError = recalc && children.Count == 2 && children[0].name == "f" && MacNameErrorFormula(children[0].text) &&
                children[1].name == "v" && children[1].attrs.Count == 0 && children[1].text == "#NAME?";
            if (!nameError && replacing) special = true;
        }
        bool invalidate = hasFormula || formulaResult;
        var address = ColumnName(colNumber) + rowNumber.ToString(CultureInfo.InvariantCulture);
        if (dynamicOwner && (!dynamicFormula || children.Count(c => c.name == "f") != 1 ||
            children.Any(c => c.name == "is" || c.name == "f" && string.IsNullOrWhiteSpace(c.text)) ||
            children.Count(c => c.name == "v") > 1)) throw InvalidArrayMetadata();
        if (dynamicResult && !dynamicOwner && (hasFormula || attributes.Any(a => a.name == "cm" || a.name == "vm" && !richError)))
            throw InvalidArrayMetadata();
        if (edit != null && (special || hasFormula && (!replacing || children.Count(c => c.name == "f") != 1 ||
            formulaResult && !dynamicOwner)))
            throw new Exception($"{sheetName}!{address} holds a formula that StatsDirect cannot change. Undo the change to this cell, then save.");
        if (replacing && hasFormula && !edit.FormulaEntry.Reads(children.First(c => c.name == "f").text, sheetName, dynamicOwner))
            throw new InvalidDataException($"{sheetName}!{address} holds a formula that StatsDirect cannot change. Undo the change to this cell, then save.");
        writer.WriteStartElement("c", MainNs);
        string style = attributes.FirstOrDefault(a => a.name == "s" && a.ns.Length == 0).value;
        if (edit != null) {
            foreach (var a in attributes) if (a.ns.Length == 0 && (a.name == "t" || a.name == "s" || a.name == "r" ||
                (nameError || richError) && a.name == "vm" || dynamicOwner && a.name == "cm")) continue;
                else writer.WriteAttributeString(a.prefix, a.name, a.ns, a.value);
            writer.WriteAttributeString("r", address);
            WriteCellValue(writer, edit, editIndex, styleFor(edit, editIndex, style), false, date1904, recalc, held, sheet);
            foreach (var c in children) if (c.name != "v" && c.name != "is" && c.name != "f") writer.WriteRaw(c.innerXml);
        } else {
            foreach (var a in attributes) {
                if (a.ns.Length == 0 && a.name == "r") { writer.WriteAttributeString("r", address); continue; }
                // Verified rich #NAME? metadata describes the old value, not the
                // expression. Drop its index along with the invalidated cache.
                if (invalidate && a.ns.Length == 0 && (a.name == "t" || (nameError || richError) && a.name == "vm")) continue;
                writer.WriteAttributeString(a.prefix, a.name, a.ns, a.value);
            }
            if (attributes.All(a => a.name != "r")) writer.WriteAttributeString("r", address);
            bool noValue = !children.Any(c => c.name == "v" && !string.IsNullOrEmpty(c.text));
            // Without holds from the page (held < 0), an error value in the file or an earlier marker keeps the refusal, on a
            // formula of plain form. With them the session decides, for every form of formula: a formula that has been
            // corrected is not refused, a filled-down formula is not missed, and an array that rightly holds an error is not
            // put on hold.
            bool refusal = held < 0
                ? (dynamicOwner || scalarFormula) && (failedChild || attributes.Any(a => a.ns.Length == 0 && a.name == "t" && a.value == "e")) || hasFormula && recheck && noValue
                : hasFormula && (held & 1) != 0;
            if (refusal) writer.WriteComment(SpillRecheck);
            if (hasFormula && (held < 0 ? disputed && noValue : (held & 2) != 0)) writer.WriteComment(HeldResult);
            foreach (var c in children) {
                if (invalidate && (c.name == "v" || c.name == "is")) continue;
                if (c.text != null) {
                    writer.WriteStartElement(c.name, MainNs);
                    foreach (var a in c.attrs)
                        writer.WriteAttributeString(a.prefix, a.name, a.ns,
                            dynamicOwner && c.name == "f" && a.name == "ref" && a.ns.Length == 0 ? ArrayReference(sheet, rowNumber - 1, colNumber - 1) : a.value);
                    writer.WriteString(c.text); writer.WriteEndElement();
                }
                else writer.WriteRaw(c.innerXml);
            }
            if (invalidate) uncached++;
        }
        writer.WriteEndElement();
    }

    [UnmanagedCallersOnly]
    public static IntPtr Invoke(IntPtr input) => Marshal.StringToCoTaskMemUTF8(Execute(Marshal.PtrToStringUTF8(input) ?? "{}"));
    // Cells copied in Excel (WorkbookClipboard.cs). The copy can be a workbook of many megabytes, so it comes as it is, not inside JSON.
    [UnmanagedCallersOnly]
    public static IntPtr InvokeCopied(IntPtr copy, nint length) => Marshal.StringToCoTaskMemUTF8(Answer(() => {
        var bytes = new byte[length];
        Marshal.Copy(copy, bytes, 0, bytes.Length);
        return ReadCopiedCells(bytes);
    }));
    [UnmanagedCallersOnly]
    public static void Free(IntPtr result) => Marshal.FreeCoTaskMem(result);
}
