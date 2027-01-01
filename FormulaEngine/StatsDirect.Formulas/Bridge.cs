#nullable enable
using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace StatsDirect.Formulas;

// The two neighbours at a power of two are not equally distant. In .NET 10 even the "R" and
// JSON writers can choose text that reads back as the nearer neighbour (e.g. at 2^-25 and
// 2^-958). Check the spelling there, leaving ordinary values and small integers on the fast path.
// The binary column buffers need no conversion.
internal static class RoundTripNumber
{
    static bool Check(double value)
    {
        double x = Math.Abs(value);
        return (x < 1 || x > 9007199254740992d) && double.IsPow2(x);
    }

    internal static string Text(double value, IFormatProvider? culture = null)
    {
        culture ??= CultureInfo.InvariantCulture;
        string text = value.ToString("R", culture);
        if (Check(value) && (!double.TryParse(text, NumberStyles.Float, culture, out double back) || back != value))
            return value.ToString("G17", culture);
        return text;
    }

    internal static string ObjectText(object? value, IFormatProvider culture) =>
        value is double number ? Text(number, culture) : Convert.ToString(value, culture) ?? "";

    internal static void Write(Utf8JsonWriter writer, double value)
    {
        if (Check(value)) writer.WriteRawValue(Text(value));
        else writer.WriteNumberValue(value);
    }

    // The same numbers are also sent as properties or boxed elements of a page reply.
    internal sealed class Converter : System.Text.Json.Serialization.JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.GetDouble();
        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) => RoundTripNumber.Write(writer, value);
    }
}

/// <summary>What a load found.</summary>
public sealed class LoadReport
{
    public required Workbook Workbook { get; init; }
    public int Cells, Formulas, SavedResults, Names;
    /// <summary>
    /// The workbook counts its days from 1904. This engine's date functions count from 1900 only, so such a workbook
    /// is not one to calculate here yet; its dates were read as the 1900 calendar would number them.
    /// </summary>
    public bool Date1904;
    /// <summary>Kinds of cell the reader named that this loader does not know; such cells are loaded as text.</summary>
    public readonly SortedSet<string> UnknownKinds = [];
}

/// <summary>
/// Reads the workbook reader's reply (the JSON the Mac app's worksheet page receives when a file is opened) into a
/// workbook, and writes the cells a calculation changed as the page would need them.
/// </summary>
public static class ReaderJson
{
    struct PendingFormula
    {
        public Sheet Sheet;
        public int Row, Col, TextAt, TextLength;
        public Value Saved;
        public bool HasSaved;
    }

    /// <summary>
    /// <paramref name="withoutRegion"/> is the kind of a formula for which the reply names no formula region. In a
    /// reply of the reader's that is an ordinary formula; a file of cells made some other way, with no regions in it,
    /// may mean every formula as a dynamic one.
    /// </summary>
    public static LoadReport Load(ReadOnlySpan<byte> utf8, FormulaKind withoutRegion)
    {
        // A reply in which a formula without a region is a dynamic one names no ranges at all: which cells an array
        // formula filled is then read off the cells themselves (Workbook.InfersSavedArrays).
        var book = new Workbook { InfersSavedArrays = withoutRegion == FormulaKind.Dynamic };
        var report = new LoadReport { Workbook = book };
        var regions = new Dictionary<(Sheet, int, int), (FormulaKind Kind, int Rows, int Cols)>();
        // Formulas are placed after everything else has been read: a formula may name a sheet or a workbook name that
        // comes later in the file. Their text waits in one buffer, so that a filled column costs no string per cell.
        var pending = new List<PendingFormula>();
        char[] formulaText = ArrayPool<char>.Shared.Rent(1 << 16);
        int formulaChars = 0;
        var kinds = new Dictionary<string, int>(StringComparer.Ordinal);
        // The rows each worksheet hides (null: its list could not be read), and the worksheets a filter is at work on.
        var hiddenRows = new Dictionary<Sheet, List<(int First, int Last)>?>();
        var filtered = new HashSet<string>(StringComparer.Ordinal);
        // The names that belong to one worksheet, with that worksheet's name: given once every worksheet is there.
        var ownNames = new List<(string Name, string Formula, string Sheet)>();
        book.BeginLoad();
        try
        {
            var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { MaxDepth = 64 });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new FormatException("The reader's reply is not a JSON object.");
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                if (reader.ValueTextEquals("sheets"u8))
                {
                    reader.Read();
                    if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                    while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                        ReadSheet(ref reader, utf8, book, report, pending, ref formulaText, ref formulaChars, regions, hiddenRows);
                }
                else if (reader.ValueTextEquals("calculation"u8))
                {
                    reader.Read();
                    if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                    while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                    {
                        bool names = reader.ValueTextEquals("names"u8), filters = reader.ValueTextEquals("activeFilters"u8);
                        reader.Read();
                        if (filters && reader.TokenType == JsonTokenType.StartArray)
                        {
                            // The worksheets on which the file has a filter at work, by their names.
                            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                                if (reader.TokenType == JsonTokenType.String) filtered.Add(reader.GetString()!);
                                else reader.Skip();
                            continue;
                        }
                        if (!names || reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                        while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                        {
                            string? name = null, formula = null, own = null;
                            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                            {
                                bool isName = reader.ValueTextEquals("name"u8), isFormula = reader.ValueTextEquals("formula"u8), isSheet = reader.ValueTextEquals("sheet"u8);
                                reader.Read();
                                if (isName && reader.TokenType == JsonTokenType.String) name = reader.GetString();
                                else if (isFormula && reader.TokenType == JsonTokenType.String) formula = reader.GetString();
                                else if (isSheet && reader.TokenType == JsonTokenType.String) own = reader.GetString();
                                else reader.Skip();
                            }
                            if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(formula))
                            {
                                if (own == null) book.DefineName(name, formula);
                                else ownNames.Add((name, formula, own));
                                report.Names++;
                            }
                        }
                    }
                }
                else { reader.Read(); reader.Skip(); }
            }
            foreach (var (name, formula, own) in ownNames)
                book.DefineName(name, formula, book.FindSheet(own) ?? throw new FormatException("A name belongs to a worksheet the reply does not have."));
            foreach (var f in pending)
            {
                var kind = withoutRegion;
                int rows = 1, cols = 1;
                if (regions.Count != 0 && regions.TryGetValue((f.Sheet, f.Row, f.Col), out var region)) (kind, rows, cols) = region;
                f.Sheet.LoadFormula(f.Row, f.Col, formulaText.AsSpan(f.TextAt, f.TextLength), f.Saved, f.HasSaved, false, kind, rows, cols);
            }
            // Which rows the file hides, and where a filter is at work: SUBTOTAL and AGGREGATE turn on both, and the
            // engine works neither out until it is told. A reply names the hidden rows of a worksheet that has any.
            foreach (var sheet in book.Sheets)
                if (!hiddenRows.TryGetValue(sheet, out var runs)) sheet.SetHiddenRows([], filtered.Contains(sheet.Name));
                else if (runs != null) sheet.SetHiddenRows(runs, filtered.Contains(sheet.Name));
        }
        finally
        {
            book.EndLoad();
            ArrayPool<char>.Shared.Return(formulaText);
        }
        return report;
    }

    static void ReadSheet(ref Utf8JsonReader reader, ReadOnlySpan<byte> utf8, Workbook book, LoadReport report,
        List<PendingFormula> pending, ref char[] formulaText, ref int formulaChars, Dictionary<(Sheet, int, int), (FormulaKind Kind, int Rows, int Cols)> regions,
        Dictionary<Sheet, List<(int First, int Last)>?> hiddenRows)
    {
        Sheet? sheet = null;
        List<(int Row, int Col, FormulaKind Kind, int Rows, int Cols)>? found = null;
        List<(int First, int Last)>? hidden = null;
        bool hiddenRead = true;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            if (reader.ValueTextEquals("name"u8))
            {
                reader.Read();
                sheet = book.AddSheet(reader.GetString() ?? "");
            }
            else if (reader.ValueTextEquals("cells"u8))
            {
                reader.Read();
                if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                sheet ??= book.AddSheet("Sheet" + (book.Sheets.Count + 1));
                while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                    ReadCell(ref reader, utf8, sheet, report, pending, ref formulaText, ref formulaChars);
            }
            else if (reader.ValueTextEquals("date1904"u8))
            {
                reader.Read();
                if (reader.TokenType == JsonTokenType.True) report.Date1904 = true;
                else reader.Skip();
            }
            else if (reader.ValueTextEquals("formulaRegions"u8))
            {
                // The range each array formula stands at the head of, and which kind of array formula it is.
                reader.Read();
                if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                {
                    int firstRow = -1, lastRow = -1, firstColumn = -1, lastColumn = -1;
                    var kind = FormulaKind.NotRead;
                    while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                    {
                        bool isFirstRow = reader.ValueTextEquals("firstRow"u8), isLastRow = reader.ValueTextEquals("lastRow"u8);
                        bool isFirstColumn = reader.ValueTextEquals("firstColumn"u8), isLastColumn = reader.ValueTextEquals("lastColumn"u8);
                        bool isKind = reader.ValueTextEquals("arrayKind"u8);
                        reader.Read();
                        if (isKind && reader.TokenType == JsonTokenType.String) kind = FormulaSession.RegionKind(reader.GetString());
                        else if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int number))
                        {
                            if (isFirstRow) firstRow = number;
                            else if (isLastRow) lastRow = number;
                            else if (isFirstColumn) firstColumn = number;
                            else if (isLastColumn) lastColumn = number;
                        }
                        else reader.Skip();
                    }
                    if (firstRow < 0 || firstColumn < 0) continue;
                    // A region that is not a range is one this engine does not read.
                    bool range = lastRow >= firstRow && lastColumn >= firstColumn;
                    (found ??= []).Add(range ? (firstRow, firstColumn, kind, lastRow - firstRow + 1, lastColumn - firstColumn + 1) : RangeNotKnown(firstRow, firstColumn));
                }
            }
            else if (reader.ValueTextEquals("hiddenSpans"u8))
            {
                // The rows and the columns the file hides, each run from its first to its last, counted from zero:
                // {"columns":false,"first":2,"last":4}. Only the rows matter to a calculation.
                reader.Read();
                if (reader.TokenType != JsonTokenType.StartArray) { hiddenRead = false; reader.Skip(); continue; }
                hidden ??= [];
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType != JsonTokenType.StartObject) { hiddenRead = false; reader.Skip(); continue; }
                    bool columns = false, said = false;
                    int first = -1, last = -1;
                    while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                    {
                        bool isColumns = reader.ValueTextEquals("columns"u8), isFirst = reader.ValueTextEquals("first"u8), isLast = reader.ValueTextEquals("last"u8);
                        reader.Read();
                        if (isColumns && reader.TokenType is JsonTokenType.True or JsonTokenType.False) { columns = reader.TokenType == JsonTokenType.True; said = true; }
                        else if ((isFirst || isLast) && reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int number))
                        {
                            if (isFirst) first = number; else last = number;
                        }
                        else reader.Skip();
                    }
                    if (columns) continue;
                    // A run that does not say what it is of, or is not on the worksheet: the hidden rows are not known.
                    if (!said || first < 0 || last < first || last >= Sheet.MaxRows) hiddenRead = false;
                    else hidden.Add((first, last));
                }
            }
            else { reader.Read(); reader.Skip(); }
        }
        if (sheet != null && (hidden != null || !hiddenRead)) hiddenRows[sheet] = hiddenRead ? hidden : null;
        if (found == null || sheet == null) return;
        foreach (var (row, col, kind, rows, cols) in found)
            // Two regions at one cell: the file does not say one thing about that formula.
            if (!regions.TryAdd((sheet, row, col), (kind, rows, cols)))
            {
                var (_, _, _, most, widest) = RangeNotKnown(row, col);
                regions[(sheet, row, col)] = (FormulaKind.NotRead, most, widest);
            }
    }

    /// <summary>
    /// An array formula whose range the file does not say, or says in two ways, is not read. Any value to the right of
    /// it and below may be one of its results, so the formula is given that whole part of the worksheet: far more than
    /// an array may have, and refused with everything it holds (Workbook.SettleClaims).
    /// </summary>
    static (int Row, int Col, FormulaKind Kind, int Rows, int Cols) RangeNotKnown(int row, int col) =>
        (row, col, FormulaKind.NotRead, Math.Max(Sheet.MaxRows - row, 1), Math.Max(Sheet.MaxColumns - col, 1));

    static void ReadCell(ref Utf8JsonReader reader, ReadOnlySpan<byte> utf8, Sheet sheet, LoadReport report,
        List<PendingFormula> pending, ref char[] formulaText, ref int formulaChars)
    {
        int row = -1, col = -1;
        // Where the text and the formula stand in the input, or their strings where they hold escapes.
        int textAt = 0, textLength = -1, formulaAt = 0, formulaLength = 0;
        string? textString = null, formulaString = null;
        byte kind = 0;      // n number, t text, b blank, d date and time, s time or duration, e error, l logical, ? unknown
        string? unknownKind = null;
        bool savedEmpty = false;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            if (reader.ValueTextEquals("col"u8)) { reader.Read(); col = reader.GetInt32(); }
            else if (reader.ValueTextEquals("row"u8)) { reader.Read(); row = reader.GetInt32(); }
            else if (reader.ValueTextEquals("text"u8))
            {
                reader.Read();
                if (reader.TokenType != JsonTokenType.String) { reader.Skip(); continue; }
                if (reader.ValueIsEscaped) textString = reader.GetString();
                else { textAt = (int)reader.TokenStartIndex + 1; textLength = reader.ValueSpan.Length; }
            }
            else if (reader.ValueTextEquals("formula"u8))
            {
                reader.Read();
                if (reader.TokenType != JsonTokenType.String) { reader.Skip(); continue; }
                if (reader.ValueIsEscaped) formulaString = reader.GetString();
                else { formulaAt = (int)reader.TokenStartIndex + 1; formulaLength = reader.ValueSpan.Length; }
            }
            else if (reader.ValueTextEquals("kind"u8))
            {
                reader.Read();
                if (reader.ValueTextEquals("number"u8)) kind = (byte)'n';
                else if (reader.ValueTextEquals("text"u8)) kind = (byte)'t';
                else if (reader.ValueTextEquals("blank"u8)) kind = (byte)'b';
                else if (reader.ValueTextEquals("datetime"u8)) kind = (byte)'d';
                else if (reader.ValueTextEquals("timespan"u8)) kind = (byte)'s';
                else if (reader.ValueTextEquals("error"u8)) kind = (byte)'e';
                else if (reader.ValueTextEquals("boolean"u8) || reader.ValueTextEquals("logical"u8) || reader.ValueTextEquals("bool"u8)) kind = (byte)'l';
                else { kind = (byte)'?'; unknownKind = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; }
            }
            else if (reader.ValueTextEquals("savedEmpty"u8)) { reader.Read(); savedEmpty = reader.TokenType == JsonTokenType.True; }
            else { reader.Read(); reader.Skip(); }
        }
        if (row < 0 || col < 0 || row >= Sheet.MaxRows || col >= Sheet.MaxColumns) return;
        if (unknownKind != null) report.UnknownKinds.Add(unknownKind);
        report.Cells++;

        ReadOnlySpan<byte> text = textString == null && textLength >= 0 ? utf8.Slice(textAt, textLength) : default;
        Value value = default;
        bool has = true;
        switch (kind)
        {
            case (byte)'n':
                if (textString == null && Utf8Parser.TryParse(text, out double number, out int used) && used == text.Length && double.IsFinite(number)) value = Value.Num(number);
                else value = Text(textString, text);
                break;
            case (byte)'b': has = false; break;
            case (byte)'d':
            {
                string s = textString ?? Encoding.UTF8.GetString(text);
                value = DateSerial.TryFromSheetText(s, false, out double serial) ? Value.Num(serial) : Value.Str(s);
                break;
            }
            case (byte)'s':
            {
                string s = textString ?? Encoding.UTF8.GetString(text);
                value = DateSerial.TryDurationDays(s, out double days) ? Value.Num(days) : Value.Str(s);
                break;
            }
            case (byte)'e':
            {
                string s = textString ?? Encoding.UTF8.GetString(text);
                value = Value.ErrorOfRecord(s);
                break;
            }
            case (byte)'l':
            {
                string s = textString ?? Encoding.UTF8.GetString(text);
                value = s.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || s == "1" ? Value.Bool(true)
                    : s.Equals("FALSE", StringComparison.OrdinalIgnoreCase) || s == "0" ? Value.Bool(false) : Value.Str(s);
                break;
            }
            default: value = Text(textString, text); break;
        }

        bool isFormula = formulaString != null ? formulaString.Length > 0 : formulaLength > 0;
        if (!isFormula)
        {
            // The reader leaves out a cell that holds nothing. One it lists without a value holds an empty text in the
            // file, which Excel does not take for an empty cell: it is counted by COUNTA, and adding to it is #VALUE!.
            sheet.SetValue(row, col, has ? value : Value.Str(""));
            return;
        }
        // A formula whose saved result is an empty text; without the mark, the file saved no result for it.
        if (!has && savedEmpty) { value = Value.Str(""); has = true; }
        int needed = formulaString?.Length ?? Encoding.UTF8.GetMaxCharCount(formulaLength);
        if (formulaChars + needed > formulaText.Length)
        {
            var larger = ArrayPool<char>.Shared.Rent(Math.Max(formulaText.Length * 2, formulaChars + needed));
            formulaText.AsSpan(0, formulaChars).CopyTo(larger);
            ArrayPool<char>.Shared.Return(formulaText);
            formulaText = larger;
        }
        int written;
        if (formulaString != null) { formulaString.CopyTo(formulaText.AsSpan(formulaChars)); written = formulaString.Length; }
        else written = Encoding.UTF8.GetChars(utf8.Slice(formulaAt, formulaLength), formulaText.AsSpan(formulaChars));
        pending.Add(new PendingFormula { Sheet = sheet, Row = row, Col = col, TextAt = formulaChars, TextLength = written, Saved = value, HasSaved = has });
        formulaChars += written;
        report.Formulas++;
        if (has) report.SavedResults++;
    }

    static Value Text(string? textString, ReadOnlySpan<byte> text) => Value.Str(textString ?? Encoding.UTF8.GetString(text));

    /// <summary>
    /// Writes the results that the last calculation worked out, as the worksheet page is sent them (WriteChanged).
    /// Returns the number of results written.
    /// </summary>
    public static int WriteChanges(Workbook book, IBufferWriter<byte> output)
    {
        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { SkipValidation = true });
        writer.WriteStartObject();
        int results = WriteChanged(book, writer);
        writer.WriteEndObject();
        writer.Flush();
        return results;
    }

    /// <summary>The fewest results standing one below another in a column that go to the page as one block, not cell by cell.</summary>
    internal const int BlockFrom = 8;

    /// <summary>
    /// The results of the last calculation, as members of an object the caller has begun: "cells", one object for each
    /// result that stands alone or with a few others (WriteCell), and "blocks", one for each eight or more results that
    /// stand one below another in a column (WriteBlock); "blocks" is left out when there is none. A column of twenty
    /// thousand results, or the cells an array formula fills, is then one block and not as many objects.
    /// Returns the number of results.
    /// </summary>
    internal static int WriteChanged(Workbook book, Utf8JsonWriter writer)
    {
        int results = 0;
        bool blocks = false;
        writer.WriteStartArray("cells"u8);
        foreach (var (sheet, col, row0, row1) in book.LastRecalculated)
        {
            var column = sheet.ColOrNull(col);
            if (column == null) continue;
            int last = Math.Min(row1, column.Capacity - 1);
            if (last - row0 + 1 >= BlockFrom) { blocks = true; continue; }
            for (int row = row0; row <= last; row++) { WriteCell(writer, sheet.Index, row, col, column); results++; }
        }
        writer.WriteEndArray();
        if (!blocks) return results;
        writer.WriteStartArray("blocks"u8);
        foreach (var (sheet, col, row0, row1) in book.LastRecalculated)
        {
            var column = sheet.ColOrNull(col);
            if (column == null) continue;
            int last = Math.Min(row1, column.Capacity - 1);
            if (last - row0 + 1 < BlockFrom) continue;
            WriteBlock(writer, sheet.Index, col, column, row0, last);
            results += last - row0 + 1;
        }
        writer.WriteEndArray();
        return results;
    }

    /// <summary>
    /// The cells of one column from row0 to row1 as the page is told of them together: "s" the sheet, "c" the column
    /// and "r" the first row, from zero; "n" how many cells; then their values in one of two forms.
    ///   Where at least half of them are numbers: "d", the numbers themselves as base64 of eight bytes each, the least
    ///   significant first (0 stands at the place of a cell that is not a number), and "x", the cells that are not
    ///   numbers, each as its place among the n and its value; "x" is left out when every cell is a number.
    ///   Otherwise: "v", the n values in order.
    /// A value in "x" or "v" is a text, true or false, an error as {"e":"#DIV/0!"}, null for an empty cell, and in "v"
    /// a number. Last come "preview" (for viewing only), "saved" (for viewing only as the file's own result, which
    /// nothing here has confirmed), "held" (on hold) and "spill" (put there by another cell's array formula), each a
    /// list of pairs: the first and the last place of a stretch of cells that carry the mark;
    /// a mark that no cell carries is left out.
    /// Numbers go as their bytes because that is what costs least on both sides: writing 140,000 numbers as text took
    /// from 0.6 ms (whole numbers) to 13 ms (full precision) and reading them 0.8 to 2.5 ms; as bytes it is under
    /// 0.5 ms together, and nothing is rounded on the way.
    /// </summary>
    internal static void WriteBlock(Utf8JsonWriter writer, int sheet, int col, Column column, int row0, int row1)
    {
        int count = row1 - row0 + 1;
        ReadOnlySpan<byte> kinds = column.Kinds.AsSpan(row0, count);
        ReadOnlySpan<double> numbers = column.Numbers.AsSpan(row0, count);
        int others = count - kinds.Count((byte)ValueKind.Number);
        writer.WriteStartObject();
        writer.WriteNumber("s"u8, sheet);
        writer.WriteNumber("c"u8, col);
        writer.WriteNumber("r"u8, row0);
        writer.WriteNumber("n"u8, count);
        if (others == 0) WriteDoubles(writer, numbers);
        else if (others * 2L <= count)
        {
            double[] rented = ArrayPool<double>.Shared.Rent(count);
            try
            {
                var copy = rented.AsSpan(0, count);
                numbers.CopyTo(copy);
                for (int i = 0; i < count; i++)
                    if (kinds[i] != (byte)ValueKind.Number) copy[i] = 0;
                WriteDoubles(writer, copy);
            }
            finally { ArrayPool<double>.Shared.Return(rented); }
            writer.WriteStartArray("x"u8);
            for (int i = 0; i < count; i++)
            {
                if (kinds[i] == (byte)ValueKind.Number) continue;
                writer.WriteNumberValue(i);
                WriteOther(writer, column, row0 + i);
            }
            writer.WriteEndArray();
        }
        else
        {
            writer.WriteStartArray("v"u8);
            for (int i = 0; i < count; i++)
            {
                if (kinds[i] == (byte)ValueKind.Number) RoundTripNumber.Write(writer, numbers[i]);
                else WriteOther(writer, column, row0 + i);
            }
            writer.WriteEndArray();
        }
        if (column.Flags != null)
        {
            WriteMarked(writer, "preview"u8, column.Flags, (byte)CellFlags.Unchecked, (byte)CellFlags.Unchecked, row0, row1);
            WriteMarked(writer, "saved"u8, column.Flags, SavedMask, SavedMask, row0, row1);
            WriteMarked(writer, "held"u8, column.Flags, (byte)CellFlags.Held, (byte)CellFlags.Held, row0, row1);
            WriteMarked(writer, "spill"u8, column.Flags, (byte)CellFlags.Spilled, (byte)CellFlags.Spilled, row0, row1);
        }
        writer.WriteEndObject();
    }

    /// <summary>"d": numbers as base64 of their eight bytes each, the least significant byte first.</summary>
    static void WriteDoubles(Utf8JsonWriter writer, ReadOnlySpan<double> values)
    {
        if (BitConverter.IsLittleEndian) { writer.WriteBase64String("d"u8, MemoryMarshal.AsBytes(values)); return; }
        byte[] rented = ArrayPool<byte>.Shared.Rent(values.Length * sizeof(double));
        try
        {
            for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteDoubleLittleEndian(rented.AsSpan(i * sizeof(double)), values[i]);
            writer.WriteBase64String("d"u8, rented.AsSpan(0, values.Length * sizeof(double)));
        }
        finally { ArrayPool<byte>.Shared.Return(rented); }
    }

    /// <summary>A cell that is not a number, as a value of a block: a text, true or false, an error, or null for an empty cell.</summary>
    static void WriteOther(Utf8JsonWriter writer, Column column, int row)
    {
        switch ((ValueKind)column.Kinds[row])
        {
            case ValueKind.Text: writer.WriteStringValue(column.Texts![row]); break;
            case ValueKind.Boolean: writer.WriteBooleanValue(column.Numbers[row] != 0); break;
            case ValueKind.Error:
                writer.WriteStartObject();
                writer.WriteString("e"u8, Value.ErrorText((ErrorCode)(int)column.Numbers[row]));
                writer.WriteEndObject();
                break;
            default: writer.WriteNullValue(); break;
        }
    }

    /// <summary>
    /// "saved": for viewing only because the value is the file's and nothing here has confirmed it, as opposed to a
    /// result worked out here that this engine does not vouch for. A result on hold says so too while it is the file's
    /// that stands there: a file saved by the app holds none, and such a formula shows on hold what was worked out here.
    /// </summary>
    const byte SavedMask = (byte)(CellFlags.Saved | CellFlags.Unchecked);

    static void WriteMarked(Utf8JsonWriter writer, ReadOnlySpan<byte> name, byte[] flags, byte mask, byte mark, int row0, int row1)
    {
        bool any = false;
        for (int row = row0; row <= row1; row++)
        {
            if ((flags[row] & mask) != mark) continue;
            int first = row;
            while (row < row1 && (flags[row + 1] & mask) == mark) row++;
            if (!any) { writer.WriteStartArray(name); any = true; }
            writer.WriteNumberValue(first - row0);
            writer.WriteNumberValue(row - row0);
        }
        if (any) writer.WriteEndArray();
    }

    /// <summary>
    /// One cell as the page is told of it: sheet, row and column from zero; the value as "n" (number), "t" (text), "b"
    /// (true or false) or "e" (an error's text), none of them for an empty cell; "preview" when the value is for viewing
    /// only, "saved" when that is because it is the file's own result and nothing here has confirmed it, "held" when
    /// it is on hold, "spill" when another cell's array formula put it there.
    /// </summary>
    internal static void WriteCell(Utf8JsonWriter writer, int sheet, int row, int col, Column column)
    {
        writer.WriteStartObject();
        writer.WriteNumber("s"u8, sheet);
        writer.WriteNumber("r"u8, row);
        writer.WriteNumber("c"u8, col);
        switch ((ValueKind)column.Kinds[row])
        {
            case ValueKind.Number: writer.WritePropertyName("n"u8); RoundTripNumber.Write(writer, column.Numbers[row]); break;
            case ValueKind.Text: writer.WriteString("t"u8, column.Texts![row]); break;
            case ValueKind.Boolean: writer.WriteBoolean("b"u8, column.Numbers[row] != 0); break;
            case ValueKind.Error: writer.WriteString("e"u8, Value.ErrorText((ErrorCode)(int)column.Numbers[row])); break;
        }
        if (column.Flags != null)
        {
            byte flags = column.Flags[row];
            if ((flags & (byte)CellFlags.Unchecked) != 0) writer.WriteBoolean("preview"u8, true);
            if ((flags & SavedMask) == SavedMask) writer.WriteBoolean("saved"u8, true);
            if ((flags & (byte)CellFlags.Held) != 0) writer.WriteBoolean("held"u8, true);
            if ((flags & (byte)CellFlags.Spilled) != 0) writer.WriteBoolean("spill"u8, true);
        }
        writer.WriteEndObject();
    }

    /// <summary>
    /// Which cells the last calculation worked out, without their values: sheet, column, first and last row of each
    /// run. With it a page knows what to draw again, and asks only for the values of the cells it shows (WriteWindow).
    /// Returns the number of runs.
    /// </summary>
    public static int WriteChangedRuns(Workbook book, IBufferWriter<byte> output)
    {
        int runs = 0;
        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { SkipValidation = true });
        writer.WriteStartObject();
        writer.WriteStartArray("runs"u8);
        foreach (var (sheet, col, row0, row1) in book.LastRecalculated)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(sheet.Index);
            writer.WriteNumberValue(col);
            writer.WriteNumberValue(row0);
            writer.WriteNumberValue(row1);
            writer.WriteEndArray();
            runs++;
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
        return runs;
    }

    /// <summary>
    /// The cells of one rectangle of a sheet, row by row, as a page that shows that part of the sheet needs them: a
    /// number, a text, true or false, an error as {"e":"#DIV/0!"}, null for an empty cell. "marks" lists the cells that
    /// are for viewing only (1) or on hold (2), each as [row, column, mark].
    /// </summary>
    public static void WriteWindow(Sheet sheet, int row0, int col0, int rows, int cols, IBufferWriter<byte> output)
    {
        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { SkipValidation = true });
        var columns = new Column?[cols];
        for (int j = 0; j < cols; j++) columns[j] = sheet.ColOrNull(col0 + j);
        List<(int Row, int Col, int Mark)>? marks = null;
        bool pending = sheet.Workbook.Calc.Pending;
        writer.WriteStartObject();
        writer.WriteNumber("row"u8, row0);
        writer.WriteNumber("col"u8, col0);
        writer.WriteStartArray("values"u8);
        for (int i = 0; i < rows; i++)
        {
            int row = row0 + i;
            writer.WriteStartArray();
            for (int j = 0; j < cols; j++)
            {
                var column = columns[j];
                if (column == null || row >= column.Capacity) { writer.WriteNullValue(); continue; }
                switch ((ValueKind)column.Kinds[row])
                {
                    case ValueKind.Number: RoundTripNumber.Write(writer, column.Numbers[row]); break;
                    case ValueKind.Text: writer.WriteStringValue(column.Texts![row]); break;
                    case ValueKind.Boolean: writer.WriteBooleanValue(column.Numbers[row] != 0); break;
                    case ValueKind.Error:
                        writer.WriteStartObject();
                        writer.WriteString("e"u8, Value.ErrorText((ErrorCode)(int)column.Numbers[row]));
                        writer.WriteEndObject();
                        break;
                    default: writer.WriteNullValue(); break;
                }
                if (column.Flags == null) continue;
                byte f = column.Flags[row];
                if ((f & Column.TaintMask) != 0) (marks ??= []).Add((row, col0 + j, (f & (byte)CellFlags.Held) != 0 ? 2 : 1));
                // A result that waits to be worked out again is for viewing only until it has been (Calculator.Pending).
                else if ((f & (byte)CellFlags.Dirty) != 0 || (pending && ((f & (byte)CellFlags.Spilled) != 0 || column.HasFormula(row))))
                    (marks ??= []).Add((row, col0 + j, 1));
            }
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
        if (marks != null)
        {
            writer.WriteStartArray("marks"u8);
            foreach (var (row, col, mark) in marks)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(row);
                writer.WriteNumberValue(col);
                writer.WriteNumberValue(mark);
                writer.WriteEndArray();
            }
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
        writer.Flush();
    }
}
