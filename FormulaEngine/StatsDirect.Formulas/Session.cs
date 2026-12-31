#nullable enable
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace StatsDirect.Formulas;

/// <summary>
/// One open workbook as the worksheet page talks to it. The app opens a session with the cells its workbook reader
/// found; the page then says which cells the user changed, and is told which results changed and what they are now.
/// Requests and replies are JSON, so that the same words pass between C# and the page on the Mac and on Windows.
///
/// A cell's kind is numbered as the reader and the page number it: 0 empty, 1 number, 2 text, 3 date and time, 4 time
/// of day or duration, 5 true or false, 6 error. Kinds 3 and 4 come as the text the worksheet holds for them.
/// </summary>
public sealed class FormulaSession
{
    public Workbook Workbook { get; }

    /// <summary>What was loaded: cells, the formulas among them, and the formulas that came with a saved result.</summary>
    public int Cells { get; private set; }
    public int FormulaCells { get; private set; }
    public int SavedResults { get; private set; }
    /// <summary>Saved results that differ from the results worked out here; they are on hold.</summary>
    public int Differences { get; private set; }
    /// <summary>Milliseconds: placing the cells, and working out every saved result to check it.</summary>
    public double LoadMilliseconds { get; private set; }
    public double CheckMilliseconds { get; private set; }
    /// <summary>
    /// How many requests have changed the workbook since it was opened. A page that is given the workbook afresh asks
    /// for this: where it is not 0, the session holds edits that the page's copy of the workbook does not.
    /// </summary>
    public long Changes { get; private set; }

    /// <summary>
    /// The worksheets by the numbers the page gives them (the "sheets" request), those that are out among them, and
    /// the numbers of those that are gone for good. The worksheets the workbook was opened with are numbered from
    /// zero, in their order.
    /// </summary>
    Dictionary<int, Sheet>? pageSheets;
    readonly HashSet<int> pageSheetsGone = [];

    FormulaSession(Workbook workbook) => Workbook = workbook;

    static double Since(long started) => Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    /// <summary>
    /// The value of a cell that is not a formula, from its kind, its number and its text. A date or a time is the number
    /// that Excel stores for it; where it came without one, as from a data file, its text says which. Text that should be
    /// a date or a time and is not one that Excel can hold (a date before 1900) stays text, as it is in the file.
    /// </summary>
    public static Value CellValue(int kind, double number, string? text)
    {
        text ??= "";
        switch (kind)
        {
            case 0: return Value.Empty;
            case 1:
                if (double.IsFinite(number)) return Value.Num(number);
                return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && double.IsFinite(parsed)
                    ? Value.Num(parsed) : Value.Str(text);
            case 3 or 4 when double.IsFinite(number): return Value.Num(number);
            case 3: return DateSerial.TryFromSheetText(text, false, out double serial) ? Value.Num(serial) : Value.Str(text);
            case 4: return DateSerial.TryDurationDays(text, out double days) ? Value.Num(days) : Value.Str(text);
            case 5:
                return text.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || text == "1" ? Value.Bool(true)
                    : text.Equals("FALSE", StringComparison.OrdinalIgnoreCase) || text == "0" ? Value.Bool(false) : Value.Str(text);
            case 6: return Value.ErrorOfRecord(text);
            default: return Value.Str(text);
        }
    }

    // ---- opening ----

    /// <summary>Takes the cells of a workbook as its reader found them, sheet by sheet, and makes the session.</summary>
    public sealed class Builder
    {
        readonly Workbook book = new();
        readonly List<(Sheet Sheet, int Row, int Col, string Formula, Value Saved, bool HasSaved, bool Held, FormulaKind Kind, int Rows, int Cols)> formulas = [];
        readonly long started = Stopwatch.GetTimestamp();
        int cells, saved;
        bool finished;

        /// <param name="region">How the person at the computer writes dates and numbers (Workbook.Region).</param>
        public Builder(Region? region = null) { book.Region = region; book.BeginLoad(); }

        public Sheet AddSheet(string name) => book.AddSheet(name);

        /// <summary>A name of the workbook, or with <paramref name="scope"/> a name that belongs to that worksheet alone (Workbook.DefineName).</summary>
        public void DefineName(string name, string refersTo, Sheet? scope = null) => book.DefineName(name, refersTo, scope);

        /// <summary>
        /// One cell, as the workbook reader lists it. The reader leaves out a cell that holds nothing, so a cell that
        /// comes here with kind 0 and no formula holds an empty text in the file, which Excel does not take for an
        /// empty cell. A formula comes with the result the file saved for it, as the kind, number and text of that
        /// result: kind 0 when the file had none, or, with <paramref name="savedEmptyText"/>, when the saved result is
        /// an empty text. <paramref name="held"/>: the result was on hold when the workbook was last saved.
        /// <paramref name="formulaKind"/> says how the file holds the formula (see <see cref="RegionKind"/>), and
        /// <paramref name="rows"/> and <paramref name="cols"/> the range the file says it fills. A formula of which the
        /// file says nothing more is an ordinary one.
        /// </summary>
        public void AddCell(Sheet sheet, int row, int col, int kind, double number, string? text, string? formula, bool held = false,
            bool savedEmptyText = false, FormulaKind formulaKind = FormulaKind.Ordinary, int rows = 1, int cols = 1)
        {
            if ((uint)row >= Sheet.MaxRows || (uint)col >= Sheet.MaxColumns) return;
            cells++;
            var value = CellValue(kind, number, text);
            if (string.IsNullOrEmpty(formula))
            {
                sheet.SetValue(row, col, value.IsEmpty ? Value.Str("") : value);
                return;
            }
            bool hasSaved = !value.IsEmpty || savedEmptyText;
            if (value.IsEmpty && savedEmptyText) value = Value.Str("");
            // Formulas are placed last: one may name a sheet that comes later in the file.
            formulas.Add((sheet, row, col, formula, value, hasSaved, held, formulaKind, rows, cols));
            if (hasSaved) saved++;
        }

        /// <summary>Places the formulas, works out those that came without a result, and checks every saved result.</summary>
        public FormulaSession Finish()
        {
            if (finished) throw new InvalidOperationException("This workbook has been opened already.");
            finished = true;
            try
            {
                foreach (var f in formulas) f.Sheet.LoadFormula(f.Row, f.Col, f.Formula, f.Saved, f.HasSaved, f.Held, f.Kind, f.Rows, f.Cols);
            }
            finally { book.EndLoad(); }
            var session = new FormulaSession(book) { Cells = cells, FormulaCells = formulas.Count, SavedResults = saved };
            formulas.Clear();
            formulas.TrimExcess();
            return session.FinishOpening(started);
        }
    }

    /// <summary>
    /// How a formula is read, from what the workbook reader says of the range it stands at the head of (the arrayKind
    /// of a formula region): "dynamic" for a formula that fills what its result needs, "fixed" for an old array
    /// formula. Anything else (a data table, a range the reader could not place) is a formula this engine does not
    /// read. A formula at the head of no region is an ordinary one: <see cref="FormulaKind.Ordinary"/>.
    /// </summary>
    public static FormulaKind RegionKind(string? arrayKind) => arrayKind switch
    {
        "dynamic" => FormulaKind.Dynamic,
        "fixed" => FormulaKind.Fixed,
        _ => FormulaKind.NotRead,
    };

    /// <summary>
    /// A session from the reader's reply as JSON (the reply that carries its cells; the app itself hands the cells over
    /// in memory). Null with a reason when the workbook is not one this engine calculates.
    /// <paramref name="withoutRegion"/> is the kind of a formula for which the reply names no region: ordinary in a
    /// reply of the reader's.
    /// </summary>
    public static FormulaSession? FromReaderReply(ReadOnlySpan<byte> utf8, out string? reason, FormulaKind withoutRegion = FormulaKind.Ordinary)
    {
        long started = Stopwatch.GetTimestamp();
        var report = ReaderJson.Load(utf8, withoutRegion);
        if (report.Date1904) { reason = Date1904Reason; return null; }
        reason = null;
        var book = report.Workbook;
        var session = new FormulaSession(book) { Cells = report.Cells, FormulaCells = report.Formulas, SavedResults = report.SavedResults };
        return session.FinishOpening(started);
    }

    FormulaSession FinishOpening(long started)
    {
        // Check saved results before a missing or volatile precedent can replace them.
        // VerifySaved also works out the missing results, in dependency order.
        bool compareFirst = SavedResults != 0;
        if (SavedResults < FormulaCells)
        {
            // A file may give a result for one or more children without giving the anchor's.
            // Verify the range together. An entirely uncached range still calculates normally.
            foreach (var sheet in Workbook.Sheets)
                foreach (var area in sheet.Spills)
                {
                    var anchor = sheet.Columns[area.Col]!;
                    if (!area.FromFile || anchor.State(area.Row) != CellFlags.None) continue;
                    for (int col = area.Col; col <= area.LastCol; col++)
                    {
                        var kinds = sheet.Columns[col]!.Kinds.AsSpan(area.Row, area.Rows);
                        if (!kinds.ContainsAnyExcept((byte)ValueKind.Empty)) continue;
                        anchor.SetState(area.Row, CellFlags.Saved | CellFlags.Unchecked);
                        compareFirst = true;
                        break;
                    }
                }
        }
        if (!compareFirst) Workbook.Recalculate();
        LoadMilliseconds = Since(started);
        long check = Stopwatch.GetTimestamp();
        Keep(Workbook.Calc.CheckOpening());
        // Refresh volatile formulas only after comparison. A disagreement now stays on hold.
        // Where the file agrees, the page shows our result and its own reason for any restriction.
        if (compareFirst && Workbook.Formulas.Volatiles.Count != 0) Workbook.Recalculate();
        CheckMilliseconds = Since(check);
        return this;
    }

    /// <summary>The most differences of opening that are kept to be shown, each with the file's value and the value worked out here.</summary>
    public const int DifferencesShown = 200;

    /// <summary>The first differences that opening found, as they stood then.</summary>
    public IReadOnlyList<Difference> FirstDifferences { get; private set; } = [];

    void Keep(IReadOnlyList<Difference> found)
    {
        Differences = found.Count;
        var first = new List<Difference>(Math.Min(found.Count, DifferencesShown));
        for (int i = 0; i < found.Count && i < DifferencesShown; i++) first.Add(found[i]);
        FirstDifferences = first;
    }

    /// <summary>Why a workbook that counts its days from 1904 gets no session.</summary>
    public const string Date1904Reason = "This workbook counts its dates from 1904, which this engine does not calculate yet.";

    /// <summary>What opening found, as the page is told it.</summary>
    public void WriteOpening(Utf8JsonWriter writer)
    {
        var counts = Count();
        writer.WriteStartObject();
        writer.WriteString("engine"u8, "csharp"u8);
        writer.WriteNumber("cells"u8, Cells);
        writer.WriteNumber("formulas"u8, FormulaCells);
        writer.WriteNumber("savedResults"u8, SavedResults);
        writer.WriteNumber("differences"u8, Differences);
        // "differ": the first of them, each as [sheet, column, row, the file's value, the value worked out here], where
        // the formula stood at opening. A value is a number, a text, true or false, {"e":"#N/A"} or null for none.
        // If a different member of the array disagrees, append the column and row of that member.
        if (FirstDifferences.Count > 0)
        {
            writer.WriteStartArray("differ"u8);
            foreach (var d in FirstDifferences)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(d.Sheet.Index);
                writer.WriteNumberValue(d.Col);
                writer.WriteNumberValue(d.Row);
                WriteValue(writer, d.Saved);
                WriteValue(writer, d.Local);
                if (d.AtCol != d.Col || d.AtRow != d.Row)
                {
                    writer.WriteNumberValue(d.AtCol);
                    writer.WriteNumberValue(d.AtRow);
                }
                writer.WriteEndArray();
            }
            writer.WriteEndArray();
        }
        WriteCounts(writer, counts);
        FormulaEntry.WriteNames(writer, Workbook);
        writer.WriteNumber("loadMs"u8, Math.Round(LoadMilliseconds, 3));
        writer.WriteNumber("checkMs"u8, Math.Round(CheckMilliseconds, 3));
        writer.WriteEndObject();
    }

    static void WriteValue(Utf8JsonWriter writer, in Value value)
    {
        switch (value.Kind)
        {
            case ValueKind.Number when double.IsFinite(value.Number): RoundTripNumber.Write(writer, value.Number); break;
            case ValueKind.Text: writer.WriteStringValue(value.Text); break;
            case ValueKind.Boolean: writer.WriteBooleanValue(value.Boolean); break;
            case ValueKind.Error:
                writer.WriteStartObject();
                writer.WriteString("e"u8, Value.ErrorText(value.Error));
                writer.WriteEndObject();
                break;
            default: writer.WriteNullValue(); break;
        }
    }

    /// <summary>Formula cells of the worksheets that are in the workbook now, each as [sheet, column, row].</summary>
    static void WriteFormulaCells(Utf8JsonWriter writer, ReadOnlySpan<byte> name, IEnumerable<(Sheet Sheet, int Row, int Col)> cells)
    {
        writer.WriteStartArray(name);
        foreach (var (sheet, row, col) in cells)
        {
            if (sheet.Shelf != null || sheet.Gone) continue;
            writer.WriteStartArray();
            writer.WriteNumberValue(sheet.Index);
            writer.WriteNumberValue(col);
            writer.WriteNumberValue(row);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
    }

    // ---- the page's requests ----

    /// <summary>One changed cell. How: the way its formula is read, which the page must say; Rows and Cols: the range an old array formula fills.</summary>
    readonly record struct Edit(int Sheet, int Col, int Row, int Kind, double Number, string? Text, string? Formula,
        FormulaKind? How = null, int Rows = 1, int Cols = 1);

    /// <summary>
    /// Answers one request.
    ///   {"action":"edit","cells":[[sheet,column,row,kind,number,text,formula,how,rows,columns],...]}: the cells the user
    ///     changed, as they are now (formula without a value, or a value; kind 0 and no formula empties the cell). A
    ///     formula says how it is read: "o" an ordinary formula, "d" a dynamic array formula, "f" an old array formula,
    ///     followed by the rows and columns of the range it fills, or "n" one that is not read (FormulaKind), which
    ///     may be followed by the rows and columns of the range the file gives it. The reply
    ///     lists every result that was worked out again:
    ///     {"ok":true,"calculated":n,"cells":[...],"blocks":[...],"ms":{"apply","calculate","write"}}, with one object
    ///     in "cells" for a result (ReaderJson.WriteCell) and one in "blocks" for eight or more results that stand one
    ///     below another in a column (ReaderJson.WriteBlock: numbers as their bytes, the rest as text). Every result is
    ///     listed once. "arrays" follows: every range an array formula fills now (WriteArrays), "rooms": every range whose
    ///     empty cells an array formula may yet fill (WriteRooms), "rates": the first IRR of several ranges (WriteRates), and "formulas", how
    ///     many formula cells the workbook holds now, by which a page can tell that it holds the same workbook.
    ///   {"action":"all"}: every formula cell and every cell an array formula fills, with its value and marks, in the
    ///     same two lists, then "arrays", "rooms", "rates", "formulas", and "count", how many results there are.
    ///   {"action":"window","sheet":s,"row":r,"col":c,"rows":n,"cols":m}: the cells of one rectangle (ReaderJson.WriteWindow).
    ///   {"action":"release"}: takes every result off hold and works it out here; replies as "edit" does. The formulas
    ///     are remembered as released (CellFlags.Released).
    ///   {"action":"holds"}: {"held":[[sheet,column,row],...],"released":[...]}: the formulas on hold, and those that
    ///     were until "release". A save carries both, so that a hold outlasts it: the user's choice of the results
    ///     worked out here is for the session, and vouches for nothing in the file.
    ///   {"action":"counts"}: how many formula results are confirmed, for viewing only, and on hold; and "changes", how
    ///     many requests have changed the workbook since it was opened. "arrays" names the ranges as in "all".
    ///   {"action":"lines","sheet":s,"of":"rows"|"columns","put":true|false,"at":n,"count":k,"how":"new"|"undo"|"redo"}:
    ///     whole rows or columns of one worksheet, counted from zero, put in ("put": true) or taken out. "new" makes
    ///     the change. "undo" takes back the worksheet's latest change that stands, and "redo" makes again the one last
    ///     taken back; each names that change as it was first made, and is refused if this engine has another one
    ///     next. Replies as "edit" does: every result that was worked out again, not those that only moved.
    ///   {"action":"sheets","list":[[number,"name"],...],"gone":[number,...]}: the workbook's worksheets as they are
    ///     now, in their order, each with the number the page keeps for it; the worksheets the workbook was opened with
    ///     are numbered from zero. A new number is a new, empty worksheet; a missing one is a worksheet taken out,
    ///     which comes back when its number does, or, when "gone" names it, deleted for good; a name that differs is
    ///     a rename. Replies as "edit" does.
    ///   "hidden":[[sheet,filtered,first,last,first,last,...],...] in an "edit" or a "lines" request: the worksheets of
    ///     which the page tells which rows are hidden, each with whether a filter is at work on it (true or false) and
    ///     its hidden rows as runs, counted from zero, from the first row of a run to its last. A worksheet with no
    ///     hidden row is told with no run. It takes effect after the request's rows or columns were moved and before
    ///     anything is worked out. SUBTOTAL and AGGREGATE turn on it: the session knows it from the file at opening,
    ///     forgets it for a worksheet whose rows are put in or taken out (their Undo and Redo too), and never guesses.
    ///   "holders":[[sheet,column,row,columns,rows],...] in an "edit" request: the arrays as "arrays" named them when the
    ///     workbook was as this request makes it again (an Undo, a Redo). Of two that want the same cells the one that had
    ///     them has them again (Calculator.GiveBack). It takes effect after the cells are changed and before anything is worked
    ///     out, and settles whose turn is first, not what the formulas give. One that is not there now is passed over.
    ///   {"action":"formulas","limit":n}: the text of every formula as it reads in its cell, up to n of them (50,000
    ///     when n is left out): {"formulas":[[sheet,column,row,"text"],...],"count": how many formula cells there are}.
    ///     With "cells":[[sheet,column,row,0],...], the text of these cells alone, those that hold no formula left out.
    /// A request that cannot be read is answered {"error":"..."} and changes nothing: every changed cell is looked at
    /// before the first is applied.
    /// </summary>
    public void Handle(ReadOnlySpan<byte> request, ArrayBufferWriter<byte> reply)
    {
        using var writer = new Utf8JsonWriter(reply, new JsonWriterOptions { SkipValidation = true });
        bool changed = false;
        try
        {
            string? action = null, of = null, how = null;
            List<Edit>? edits = null;
            List<(int Key, string Name)>? list = null;
            List<int>? gone = null;
            List<(int Sheet, bool Filtered, List<(int First, int Last)> Runs)>? hidden = null;
            List<(int Sheet, int Col, int Row, int Cols, int Rows)>? holders = null;
            bool? put = null;
            int sheet = 0, row = 0, col = 0, rows = 0, cols = 0, at = 0, count = 0, limit = 50_000;
            var reader = new Utf8JsonReader(request, new JsonReaderOptions { MaxDepth = 8 });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new FormatException("The request is not a JSON object.");
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                if (reader.ValueTextEquals("action"u8)) { reader.Read(); action = reader.GetString(); }
                else if (reader.ValueTextEquals("cells"u8)) { reader.Read(); edits = ReadEdits(ref reader); }
                else if (reader.ValueTextEquals("sheet"u8)) { reader.Read(); sheet = reader.GetInt32(); }
                else if (reader.ValueTextEquals("row"u8)) { reader.Read(); row = reader.GetInt32(); }
                else if (reader.ValueTextEquals("col"u8)) { reader.Read(); col = reader.GetInt32(); }
                else if (reader.ValueTextEquals("rows"u8)) { reader.Read(); rows = reader.GetInt32(); }
                else if (reader.ValueTextEquals("cols"u8)) { reader.Read(); cols = reader.GetInt32(); }
                else if (reader.ValueTextEquals("of"u8)) { reader.Read(); of = reader.GetString(); }
                else if (reader.ValueTextEquals("how"u8)) { reader.Read(); how = reader.GetString(); }
                else if (reader.ValueTextEquals("put"u8)) { reader.Read(); put = reader.GetBoolean(); }
                else if (reader.ValueTextEquals("at"u8)) { reader.Read(); at = reader.GetInt32(); }
                else if (reader.ValueTextEquals("count"u8)) { reader.Read(); count = reader.GetInt32(); }
                else if (reader.ValueTextEquals("limit"u8)) { reader.Read(); limit = reader.GetInt32(); }
                else if (reader.ValueTextEquals("list"u8)) { reader.Read(); list = ReadSheetList(ref reader); }
                else if (reader.ValueTextEquals("gone"u8)) { reader.Read(); gone = ReadNumbers(ref reader); }
                else if (reader.ValueTextEquals("hidden"u8)) { reader.Read(); hidden = ReadHidden(ref reader); }
                else if (reader.ValueTextEquals("holders"u8)) { reader.Read(); holders = ReadHolders(ref reader); }
                else { reader.Read(); reader.Skip(); }
            }
            if (hidden != null)
            {
                if (action is not ("edit" or "lines")) throw new FormatException("Hidden rows are told with an edit, or with rows or columns put in or taken out.");
                CheckHidden(hidden);
            }
            if (holders != null)
            {
                if (action is not "edit") throw new FormatException("The arrays that have their cells back are told with an edit.");
                CheckHolders(holders);
            }
            // What is read is the result of what the workbook holds: a change made past the session is worked out first.
            if (action is "all" or "holds" or "counts" or "window" or "formulas" && Workbook.Calc.Pending) Workbook.Recalculate();
            switch (action)
            {
                case "lines":
                {
                    long started = Stopwatch.GetTimestamp();
                    if ((uint)sheet >= (uint)Workbook.Sheets.Count) throw new FormatException("There is no such sheet.");
                    bool ofRows = of switch
                    {
                        "rows" => true,
                        "columns" => false,
                        _ => throw new FormatException("A change to rows or columns says which of the two it is of."),
                    };
                    if (put == null) throw new FormatException("A change to rows or columns says whether it puts them in or takes them out.");
                    MoveLines(Workbook.Sheets[sheet], how, ofRows, put.Value, at, count);
                    changed = true;
                    if (hidden != null) TellHidden(hidden);
                    Changes++;
                    WriteRecalculation(writer, Since(started));
                    break;
                }
                case "sheets":
                {
                    long started = Stopwatch.GetTimestamp();
                    if (list == null) throw new FormatException("The worksheets are not a list.");
                    ChangeSheets(list, gone ?? []);
                    changed = true;
                    WriteRecalculation(writer, Since(started));
                    break;
                }
                case "formulas":
                    if (limit < 0 || limit > 1_000_000) throw new FormatException("That is not a number of formulas that can be sent at once.");
                    if (edits != null) foreach (var edit in edits) Validate(edit);
                    WriteFormulas(writer, limit, edits);
                    break;
                case "edit":
                {
                    long started = Stopwatch.GetTimestamp();
                    if (edits != null) foreach (var edit in edits) Validate(edit);
                    // Telling counts as a change: a page that was loaded again knows the hidden rows of the file only.
                    if (edits?.Count > 0 || hidden != null || holders != null) { Changes++; changed = true; }
                    if (hidden != null) TellHidden(hidden);
                    if (edits != null)
                    {
                        List<(Sheet Sheet, int Row, int Col, int Rows, int Cols, bool NotRead)>? ranged = null;
                        foreach (var edit in edits) Apply(edit, ref ranged);
                    }
                    if (holders != null) foreach (var (s, c, r, across, down) in holders) Workbook.Calc.GiveBack(Workbook.Sheets[s], r, c, down, across);
                    double apply = Since(started);
                    WriteRecalculation(writer, apply);
                    break;
                }
                case "release":
                {
                    long started = Stopwatch.GetTimestamp();
                    Changes++;
                    changed = true;
                    Workbook.Calc.ReleaseHolds();
                    WriteRecalculation(writer, Since(started));
                    break;
                }
                case "all": WriteAll(writer); break;
                case "holds":
                    writer.WriteStartObject();
                    WriteFormulaCells(writer, "held"u8, Workbook.Holds());
                    WriteFormulaCells(writer, "released"u8, Workbook.ReleasedHolds());
                    writer.WriteEndObject();
                    break;
                case "counts":
                    writer.WriteStartObject();
                    WriteCounts(writer, Count());
                    writer.WriteNumber("changes"u8, Changes);
                    WriteArrays(writer);
                    writer.WriteEndObject();
                    break;
                case "window":
                    if ((uint)sheet >= (uint)Workbook.Sheets.Count) throw new FormatException("There is no such sheet.");
                    if (row < 0 || col < 0 || rows < 0 || cols < 0 || rows > 100_000 || cols > Sheet.MaxColumns || rows * (long)cols > 2_000_000)
                        throw new FormatException("That is not a part of a sheet that can be sent at once.");
                    writer.Flush();
                    ReaderJson.WriteWindow(Workbook.Sheets[sheet], row, col, rows, cols, reply);
                    return;
                default: throw new FormatException("The request names no action that this session knows.");
            }
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or ArgumentException)
        {
            // Whatever was written of a reply is abandoned: the caller reads the error alone.
            writer.Flush();
            reply.Clear();
            writer.Reset(reply);
            writer.WriteStartObject();
            writer.WriteString("error"u8, e.Message);
            // The failure came after the first change: the session and its caller no longer hold the same workbook.
            if (changed) writer.WriteBoolean("lost"u8, true);
            writer.WriteEndObject();
        }
        writer.Flush();
    }

    static List<Edit> ReadEdits(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new FormatException("The changed cells are not a list.");
        var edits = new List<Edit>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartArray)
        {
            // [sheet, column, row, kind, number, text, formula, how, rows, columns]; what follows the kind may be left
            // out from the end, and number, text and formula may be null.
            int sheet = Whole(ref reader), col = Whole(ref reader), row = Whole(ref reader), kind = Whole(ref reader);
            double number = double.NaN;
            string? text = null, formula = null;
            FormulaKind? how = null;
            int rows = 1, cols = 1;
            if (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType == JsonTokenType.Number) number = reader.GetDouble();
                else if (reader.TokenType != JsonTokenType.Null) throw new FormatException("A changed cell's number is not a number.");
                if (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType == JsonTokenType.String) text = reader.GetString();
                    else if (reader.TokenType != JsonTokenType.Null) throw new FormatException("A changed cell's text is not text.");
                    if (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType == JsonTokenType.String) formula = reader.GetString();
                        else if (reader.TokenType != JsonTokenType.Null) throw new FormatException("A changed cell's formula is not text.");
                        if (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                        {
                            if (reader.TokenType != JsonTokenType.String) throw new FormatException("The way a changed formula is read is not text.");
                            if (reader.ValueTextEquals("o"u8)) how = FormulaKind.Ordinary;
                            else if (reader.ValueTextEquals("d"u8)) how = FormulaKind.Dynamic;
                            else if (reader.ValueTextEquals("n"u8)) how = FormulaKind.NotRead;
                            else if (reader.ValueTextEquals("f"u8))
                            {
                                how = FormulaKind.Fixed;
                                rows = Size(ref reader);
                                cols = Size(ref reader);
                            }
                            else throw new FormatException("A changed formula is read in a way that is not known.");
                            if (!reader.Read()) throw new FormatException("A changed cell does not end.");
                            // A formula that is not read may come with the range the file gives it, as a data table does.
                            if (how == FormulaKind.NotRead && reader.TokenType == JsonTokenType.Number)
                            {
                                if (!reader.TryGetInt32(out rows) || rows < 1) throw new FormatException("A formula's range needs its rows and columns, as whole numbers from 1.");
                                cols = Size(ref reader);
                                reader.Read();
                            }
                            if (reader.TokenType != JsonTokenType.EndArray) throw new FormatException("A changed cell has more parts than it should.");
                        }
                    }
                }
            }
            edits.Add(new Edit(sheet, col, row, kind, number, text, formula, how, rows, cols));
        }
        if (reader.TokenType != JsonTokenType.EndArray) throw new FormatException("The changed cells are not a list of lists.");
        return edits;
    }

    static List<(int Key, string Name)> ReadSheetList(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new FormatException("The worksheets are not a list.");
        var list = new List<(int, string)>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartArray)
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out int key))
                throw new FormatException("A worksheet of the list needs its number, a whole one.");
            if (!reader.Read() || reader.TokenType != JsonTokenType.String) throw new FormatException("A worksheet of the list needs its name.");
            string name = reader.GetString()!;
            if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw new FormatException("A worksheet of the list is its number and its name, and no more.");
            list.Add((key, name));
        }
        if (reader.TokenType != JsonTokenType.EndArray) throw new FormatException("The worksheets are not a list of lists.");
        return list;
    }

    static List<int> ReadNumbers(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new FormatException("The worksheets that are gone are not a list.");
        var numbers = new List<int>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out int number))
                throw new FormatException("The worksheets that are gone are named by their numbers, whole ones.");
            numbers.Add(number);
        }
        return numbers;
    }

    /// <summary>The worksheets a request tells the hidden rows of: [[sheet, filtered, first, last, first, last, ...], ...].</summary>
    static List<(int Sheet, bool Filtered, List<(int First, int Last)> Runs)> ReadHidden(ref Utf8JsonReader reader)
    {
        const string how = "Hidden rows are told for each worksheet as its number, whether a filter is at work on it, and the first and last row of each run.";
        if (reader.TokenType != JsonTokenType.StartArray) throw new FormatException(how);
        var told = new List<(int, bool, List<(int, int)>)>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartArray) throw new FormatException(how);
            if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out int sheet)) throw new FormatException(how);
            if (!reader.Read() || reader.TokenType is not (JsonTokenType.True or JsonTokenType.False)) throw new FormatException(how);
            bool filtered = reader.TokenType == JsonTokenType.True;
            var runs = new List<(int, int)>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out int first)) throw new FormatException(how);
                if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out int last)) throw new FormatException(how);
                runs.Add((first, last));
            }
            told.Add((sheet, filtered, runs));
        }
        return told;
    }

    /// <summary>Every worksheet told is looked at before the first is told: a request that cannot be followed changes nothing.</summary>
    void CheckHidden(List<(int Sheet, bool Filtered, List<(int First, int Last)> Runs)> hidden)
    {
        var seen = new HashSet<int>();
        foreach (var (sheet, _, runs) in hidden)
        {
            if ((uint)sheet >= (uint)Workbook.Sheets.Count) throw new FormatException("There is no such sheet.");
            if (!seen.Add(sheet)) throw new FormatException("A request tells the hidden rows of a worksheet once.");
            foreach (var (first, last) in runs)
                if (first < 0 || last < first || last >= Sheet.MaxRows)
                    throw new FormatException("A run of hidden rows goes from its first row to its last, both on the worksheet.");
        }
    }

    void TellHidden(List<(int Sheet, bool Filtered, List<(int First, int Last)> Runs)> hidden)
    {
        foreach (var (sheet, filtered, runs) in hidden) Workbook.Sheets[sheet].SetHiddenRows(runs, filtered);
    }

    /// <summary>The arrays that have their cells back: [[sheet, column, row, columns, rows], ...].</summary>
    static List<(int Sheet, int Col, int Row, int Cols, int Rows)> ReadHolders(ref Utf8JsonReader reader)
    {
        const string how = "An array that has its cells back is told as its sheet, column, row, columns and rows, in whole numbers.";
        if (reader.TokenType != JsonTokenType.StartArray) throw new FormatException(how);
        var told = new List<(int, int, int, int, int)>();
        Span<int> five = stackalloc int[5];
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartArray) throw new FormatException(how);
            foreach (ref int number in five)
                if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out number)) throw new FormatException(how);
            if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw new FormatException(how);
            told.Add((five[0], five[1], five[2], five[3], five[4]));
        }
        return told;
    }

    /// <summary>Every range told is looked at before the first cell is changed, as with the hidden rows.</summary>
    void CheckHolders(List<(int Sheet, int Col, int Row, int Cols, int Rows)> holders)
    {
        foreach (var (sheet, col, row, cols, rows) in holders)
        {
            if ((uint)sheet >= (uint)Workbook.Sheets.Count) throw new FormatException("There is no such sheet.");
            if ((uint)row >= Sheet.MaxRows || (uint)col >= Sheet.MaxColumns || rows < 1 || cols < 1 || row + (long)rows > Sheet.MaxRows
                || col + (long)cols > Sheet.MaxColumns || rows * (long)cols > RangeArea.MostToFill)
                throw new FormatException("The cells that an array has back are not on the sheet, or are more than an array may fill.");
        }
    }

    static int Whole(ref Utf8JsonReader reader)
    {
        if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out int value))
            throw new FormatException("A changed cell needs its sheet, column, row and kind as whole numbers.");
        return value;
    }

    static int Size(ref Utf8JsonReader reader)
    {
        if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out int value) || value < 1)
            throw new FormatException("An old array formula needs the rows and columns it fills, as whole numbers from 1.");
        return value;
    }

    void Validate(in Edit edit)
    {
        if ((uint)edit.Sheet >= (uint)Workbook.Sheets.Count) throw new FormatException("A changed cell names a sheet that is not there.");
        if ((uint)edit.Row >= Sheet.MaxRows || (uint)edit.Col >= Sheet.MaxColumns) throw new FormatException("A changed cell is outside the sheet.");
        if ((uint)edit.Kind > 6) throw new FormatException("A changed cell has a kind that is not known.");
        // The range a formula comes with lies on the sheet and has no more cells than an array may fill: found out
        // here, before the first cell of the request is changed (the second review of 19080dc2, finding 16).
        if (edit.Rows < 1 || edit.Cols < 1 || edit.Row + (long)edit.Rows > Sheet.MaxRows || edit.Col + (long)edit.Cols > Sheet.MaxColumns
            || edit.Rows * (long)edit.Cols > RangeArea.MostToFill)
            throw new FormatException("A changed formula names a range that is outside the sheet, or has more cells than an array may fill.");
        // The same text is two different formulas to Excel, by the way the file or the user entered it. Guessing
        // would give one of them the other's result.
        if (!string.IsNullOrEmpty(edit.Formula) && edit.How == null) throw new FormatException("A changed formula does not say how it is read.");
    }

    /// <summary>
    /// One changed cell. The formulas of the request that came with a range of their own are noted as it goes: a value
    /// that the same request then gives for a cell of such a range is the formula's result as the page holds it, not
    /// something typed into the cell. In the range of a formula that is not read (a data table's) it stays that
    /// formula's own, for viewing only, as when a file is read; an array formula that is read fills its range itself.
    /// Taken as typed, such a value would pass for an observation (the second review of 19080dc2, finding 9).
    /// </summary>
    void Apply(in Edit edit, ref List<(Sheet Sheet, int Row, int Col, int Rows, int Cols, bool NotRead)>? ranged)
    {
        var sheet = Workbook.Sheets[edit.Sheet];
        if (!string.IsNullOrEmpty(edit.Formula))
        {
            sheet.SetFormula(edit.Row, edit.Col, edit.Formula, edit.How!.Value, edit.Rows, edit.Cols);
            if (edit.Rows * (long)edit.Cols > 1)
            {
                var kind = sheet.GetFormulaKind(edit.Row, edit.Col);
                if (kind == FormulaKind.Fixed || (kind == FormulaKind.NotRead && sheet.GetSpillSize(edit.Row, edit.Col) != null))
                    (ranged ??= []).Add((sheet, edit.Row, edit.Col, edit.Rows, edit.Cols, kind == FormulaKind.NotRead));
            }
            return;
        }
        if (ranged != null)
            foreach (var range in ranged)
            {
                if (range.Sheet != sheet || edit.Row < range.Row || edit.Row >= range.Row + range.Rows || edit.Col < range.Col || edit.Col >= range.Col + range.Cols) continue;
                if (edit.Row == range.Row && edit.Col == range.Col) break;         // the formula's own cell: the value takes its place
                var kind = sheet.GetFormulaKind(range.Row, range.Col);
                if (range.NotRead ? kind != FormulaKind.NotRead || sheet.SpillAt(edit.Row, edit.Col) is not { } area || area.Row != range.Row || area.Col != range.Col : kind != FormulaKind.Fixed) continue;
                if (range.NotRead) sheet.SetResultInRange(edit.Row, edit.Col, CellValue(edit.Kind, edit.Number, edit.Text));
                return;
            }
        sheet.SetValue(edit.Row, edit.Col, CellValue(edit.Kind, edit.Number, edit.Text));
    }

    // ---- rows, columns and worksheets ----

    /// <summary>
    /// Rows or columns put in or taken out, such a change taken back, or one made again. Taking back and making
    /// again name the change as it was first made, and it must be the one this engine has next: the page and the
    /// engine each keep a list of their own, and the two must not part company unnoticed. What the engine refuses
    /// is an error, and nothing has changed.
    /// </summary>
    void MoveLines(Sheet sheet, string? how, bool rows, bool insert, int at, int count)
    {
        string? why;
        switch (how)
        {
            case "new":
                why = (rows, insert) switch
                {
                    (true, true) => Workbook.InsertRows(sheet, at, count),
                    (true, false) => Workbook.DeleteRows(sheet, at, count),
                    (false, true) => Workbook.InsertColumns(sheet, at, count),
                    (false, false) => Workbook.DeleteColumns(sheet, at, count),
                };
                break;
            case "undo":
            case "redo":
                bool undo = how == "undo";
                var next = undo ? Workbook.StructureToUndo(sheet) : Workbook.StructureToRedo(sheet);
                if (next != null && next.Value != (rows, insert, at, count))
                    throw new InvalidOperationException("The change to rows or columns that the page names is not the one this engine has next.");
                why = undo ? Workbook.UndoStructure(sheet) : Workbook.RedoStructure(sheet);
                break;
            default: throw new FormatException("A change to rows or columns is new, or taken back (undo), or made again (redo).");
        }
        if (why != null) throw new InvalidOperationException(why);
    }

    Dictionary<int, Sheet> PageSheets()
    {
        if (pageSheets != null) return pageSheets;
        pageSheets = [];
        foreach (var sheet in Workbook.Sheets) pageSheets[sheet.Index] = sheet;
        return pageSheets;
    }

    /// <summary>
    /// Makes the workbook's worksheets those of the page's list, in its order. The page gives each worksheet a number
    /// that the worksheet keeps. A number not seen before is a new, empty worksheet. A worksheet whose number is
    /// missing from the list is taken out, to be put back when its number returns (the page's Undo of an added
    /// worksheet, and its Redo), unless the page says that it is gone for good. A name that differs is a rename.
    ///
    /// Everything the list asks for is looked at before anything is done, and what cannot be done is refused whole:
    /// a name no worksheet can have or that two would have, worksheets in another order, a worksheet that cannot
    /// come back, no worksheet of the workbook left, worksheets that would change names with each other, and a
    /// worksheet that leaves to come back, or comes back, beside one that leaves for good (which ends every Undo).
    /// </summary>
    void ChangeSheets(List<(int Key, string Name)> list, List<int> gone)
    {
        var known = PageSheets();
        if (list.Count == 0) throw new InvalidOperationException("A workbook keeps at least one worksheet.");
        var listed = new HashSet<int>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int last = -1;
        bool stays = false, returns = false;
        foreach (var (key, name) in list)
        {
            if (!listed.Add(key)) throw new FormatException("A worksheet is in the list twice.");
            if (Workbook.SheetNameMalformed(name) is { } malformed) throw new InvalidOperationException(malformed);
            if (!names.Add(name)) throw new InvalidOperationException("Another worksheet has that name.");
            if (pageSheetsGone.Contains(key)) throw new InvalidOperationException("That worksheet cannot be put back.");
            if (!known.TryGetValue(key, out var sheet)) continue;
            if (sheet.Shelf == null)
            {
                if (sheet.Index < last) throw new InvalidOperationException("Worksheets cannot change places.");
                last = sheet.Index;
                stays = true;
            }
            else
            {
                if (sheet.Name != name) throw new InvalidOperationException("A worksheet that was taken out cannot come back under another name.");
                returns = true;
            }
        }
        if (!stays) throw new InvalidOperationException("A workbook keeps one of its worksheets through any change.");
        var leaves = new HashSet<int>();
        foreach (int key in gone)
        {
            if (!leaves.Add(key)) throw new FormatException("A worksheet is gone twice.");
            if (listed.Contains(key)) throw new FormatException("A worksheet is in the list and gone.");
            if (!known.TryGetValue(key, out var sheet) || sheet.Shelf != null) throw new InvalidOperationException("Only a worksheet of the workbook can go for good.");
        }
        var keys = new Dictionary<Sheet, int>(ReferenceEqualityComparer.Instance);
        foreach (var (key, sheet) in known) keys[sheet] = key;
        if (leaves.Count > 0)
        {
            if (returns) throw new InvalidOperationException("That worksheet cannot be put back.");
            foreach (var sheet in Workbook.Sheets)
                if (!listed.Contains(keys[sheet]) && !leaves.Contains(keys[sheet]))
                    throw new InvalidOperationException("Worksheets leave for good or to come back, not both in one change.");
        }

        // The renames, in an order in which each name is free when its turn comes.
        var inUse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var renames = new List<(Sheet Sheet, string Name)>();
        foreach (var (key, name) in list)
        {
            if (!known.TryGetValue(key, out var sheet) || sheet.Shelf != null) continue;
            inUse.Add(sheet.Name);
            if (sheet.Name != name) renames.Add((sheet, name));
        }
        var ordered = new List<(Sheet Sheet, string Name)>();
        while (renames.Count > 0)
        {
            int free = renames.FindIndex(r => !inUse.Contains(r.Name) || string.Equals(r.Name, r.Sheet.Name, StringComparison.OrdinalIgnoreCase));
            if (free < 0) throw new InvalidOperationException("Worksheets cannot change names with each other in one step.");
            inUse.Remove(renames[free].Sheet.Name);
            inUse.Add(renames[free].Name);
            ordered.Add(renames[free]);
            renames.RemoveAt(free);
        }

        // Done in this order: those that leave, the renames, those that arrive. Nothing of it should be refused now.
        Changes++;
        static void Done(string? why)
        {
            if (why != null) throw new InvalidOperationException(why);
        }
        foreach (var sheet in new List<Sheet>(Workbook.Sheets))
        {
            int key = keys[sheet];
            if (!listed.Contains(key)) Done(leaves.Contains(key) ? Workbook.DeleteSheet(sheet) : Workbook.TakeOutSheet(sheet));
        }
        // A worksheet deleted takes those that were out with it: none of them can come back.
        if (leaves.Count > 0)
            foreach (var (key, sheet) in new List<KeyValuePair<int, Sheet>>(known))
                if (sheet.Gone)
                {
                    known.Remove(key);
                    pageSheetsGone.Add(key);
                }
        foreach (var (sheet, name) in ordered) Done(Workbook.RenameSheet(sheet, name));
        for (int i = 0; i < list.Count; i++)
        {
            var (key, name) = list[i];
            if (!known.TryGetValue(key, out var sheet))
            {
                Done(Workbook.InsertSheet(i, name, out var added));
                known[key] = added!;
                // A new worksheet is empty: it hides no row and no filter is at work on it. The page says how it is
                // with the edit that follows.
                added!.SetHiddenRows([], false);
            }
            else if (sheet.Shelf != null) Done(Workbook.PutBackSheet(sheet, i));
        }
    }

    /// <summary>The text of every formula as it reads in its cell, up to a number of them, and how many formula cells there are.</summary>
    void WriteFormulas(Utf8JsonWriter writer, int limit, List<Edit>? cells)
    {
        int written = 0;
        writer.WriteStartObject();
        writer.WriteStartArray("formulas"u8);
        void Write(Sheet sheet, int row, int col)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(sheet.Index);
            writer.WriteNumberValue(col);
            writer.WriteNumberValue(row);
            writer.WriteStringValue(sheet.GetFormula(row, col));
            writer.WriteEndArray();
            written++;
        }
        if (cells != null)
        {
            foreach (var cell in cells)
                if (written < limit && Workbook.Sheets[cell.Sheet].GetFormula(cell.Row, cell.Col) != null) Write(Workbook.Sheets[cell.Sheet], cell.Row, cell.Col);
        }
        else foreach (var sheet in Workbook.Sheets)
        {
            for (int col = 0; col < sheet.Columns.Length && written < limit; col++)
            {
                var column = sheet.Columns[col];
                if (column?.Formulas == null || column.FormulaCount == 0) continue;
                for (int row = 0; row < column.Capacity && written < limit; row++)
                    if (column.Formulas[row] != 0) Write(sheet, row, col);
            }
        }
        writer.WriteEndArray();
        writer.WriteNumber("count"u8, Workbook.FormulaCellCount);
        writer.WriteEndObject();
    }

    void WriteRecalculation(Utf8JsonWriter writer, double applyMilliseconds)
    {
        long started = Stopwatch.GetTimestamp();
        int calculated = Workbook.Recalculate();
        double calculate = Since(started);
        started = Stopwatch.GetTimestamp();
        writer.WriteStartObject();
        writer.WriteBoolean("ok"u8, true);
        writer.WriteNumber("calculated"u8, calculated);
        ReaderJson.WriteChanged(Workbook, writer);
        WriteArrays(writer);
        WriteRooms(writer);
        WriteRates(writer);
        writer.WriteNumber("formulas"u8, Workbook.FormulaCellCount);
        writer.WriteStartObject("ms"u8);
        writer.WriteNumber("apply"u8, Math.Round(applyMilliseconds, 4));
        writer.WriteNumber("calculate"u8, Math.Round(calculate, 4));
        writer.WriteNumber("write"u8, Math.Round(Since(started), 4));
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    void WriteAll(Utf8JsonWriter writer)
    {
        long started = Stopwatch.GetTimestamp();
        int cells = 0;
        // Results that stand one below another in a column go as one block, as in the reply to an edit (ReaderJson.WriteChanged).
        var blocks = new List<(Sheet Sheet, int Col, int Row0, int Row1)>();
        writer.WriteStartObject();
        writer.WriteStartArray("cells"u8);
        foreach (var sheet in Workbook.Sheets)
        {
            for (int col = 0; col < sheet.Columns.Length; col++)
            {
                var column = sheet.Columns[col];
                if (column == null || (column.Formulas == null && column.Flags == null)) continue;
                for (int row = 0; row < column.Capacity; row++)
                {
                    if (!IsResult(column, row)) continue;
                    int first = row;
                    while (row + 1 < column.Capacity && IsResult(column, row + 1)) row++;
                    cells += row - first + 1;
                    if (row - first + 1 >= ReaderJson.BlockFrom) blocks.Add((sheet, col, first, row));
                    else for (int r = first; r <= row; r++) ReaderJson.WriteCell(writer, sheet.Index, r, col, column);
                }
            }
        }
        writer.WriteEndArray();
        if (blocks.Count > 0)
        {
            writer.WriteStartArray("blocks"u8);
            foreach (var (sheet, col, row0, row1) in blocks) ReaderJson.WriteBlock(writer, sheet.Index, col, sheet.Columns[col]!, row0, row1);
            writer.WriteEndArray();
        }
        WriteArrays(writer);
        WriteRooms(writer);
        WriteRates(writer);
        writer.WriteNumber("formulas"u8, Workbook.FormulaCellCount);
        writer.WriteNumber("count"u8, cells);
        writer.WriteNumber("ms"u8, Math.Round(Since(started), 4));
        writer.WriteEndObject();
    }

    /// <summary>
    /// "arrays": every range that an array formula fills as the workbook stands, each as [sheet, column, row,
    /// columns, rows] with the cell that holds the formula first; left out when there is none. Where another array formula wants
    /// some of the cells too (Calculator.SettleContests), the column and the row of that formula follow. Where it only could want
    /// some, because how large its array is is not known (Calculator.Reach), a 1 comes after them, and all three are left out if
    /// the result is not one to rely on in any case. A page that shows these results needs the ranges: their cells are the
    /// formula's own, take no typing and are not saved as values.
    /// </summary>
    void WriteArrays(Utf8JsonWriter writer)
    {
        bool any = false;
        foreach (var sheet in Workbook.Sheets)
            foreach (var area in sheet.Spills)
            {
                if (!any) { writer.WriteStartArray("arrays"u8); any = true; }
                writer.WriteStartArray();
                writer.WriteNumberValue(sheet.Index);
                writer.WriteNumberValue(area.Col);
                writer.WriteNumberValue(area.Row);
                writer.WriteNumberValue(area.Cols);
                writer.WriteNumberValue(area.Rows);
                if ((area.Rival ?? (area.Sure ? area.ReachedBy : null)) is { } rival)
                {
                    writer.WriteNumberValue(rival.Col);
                    writer.WriteNumberValue(rival.Row);
                    if (area.Rival == null) writer.WriteNumberValue(1);
                }
                writer.WriteEndArray();
            }
        if (any) writer.WriteEndArray();
    }

    /// <summary>
    /// "rooms": every range whose empty cells are no blanks to rely on, because an array formula may fill them: one that has
    /// no room, or has no result to rely on (Calculator.DoubtfulRanges). Each is [sheet, column, row, columns, rows, column of
    /// the formula or -1, known], where known is 1 for the very range that an array without room wants and 0 for all that an
    /// array of unknown size could reach. Left out when there is none. The formulas that read such a cell are marked already; an
    /// analysis reads the cells themselves.
    /// </summary>
    void WriteRooms(Utf8JsonWriter writer)
    {
        var rooms = Workbook.Calc.DoubtfulRanges();
        if (rooms.Count == 0) return;
        writer.WriteStartArray("rooms"u8);
        foreach (var room in rooms)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(room.Sheet.Index);
            writer.WriteNumberValue(room.Col);
            writer.WriteNumberValue(room.Row);
            writer.WriteNumberValue(room.ColEnd - room.Col + 1);
            writer.WriteNumberValue(room.RowEnd - room.Row + 1);
            writer.WriteNumberValue(room.Column);
            writer.WriteNumberValue(room.Known ? 1 : 0);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
    }

    /// <summary>"rates": the first formula that gives an IRR several ranges as the workbook stands (Workbook.RatesOfSeveral), as [sheet, column, row]; left out when there is none.</summary>
    void WriteRates(Utf8JsonWriter writer)
    {
        if (Workbook.FirstRateOfSeveral() is not { } first) return;
        writer.WriteStartArray("rates"u8);
        writer.WriteNumberValue(first.Sheet.Index);
        writer.WriteNumberValue(first.Col);
        writer.WriteNumberValue(first.Row);
        writer.WriteEndArray();
    }

    /// <summary>Whether the cell holds a formula or was filled by an array formula.</summary>
    static bool IsResult(Column column, int row) =>
        (column.Formulas != null && column.Formulas[row] != 0) || (column.Flags != null && (column.Flags[row] & (byte)CellFlags.Spilled) != 0);

    /// <summary>Formula results by where they stand: usable in an analysis, for viewing only, on hold.</summary>
    public (long Confirmed, long Preview, long Held, long Spilled) Count()
    {
        long confirmed = 0, preview = 0, held = 0, spilled = 0;
        foreach (var sheet in Workbook.Sheets)
        {
            foreach (var column in sheet.Columns)
            {
                if (column == null || (column.Formulas == null && column.Flags == null)) continue;
                for (int row = 0; row < column.Capacity; row++)
                {
                    bool formula = column.Formulas != null && column.Formulas[row] != 0;
                    byte flags = column.Flags == null ? (byte)0 : column.Flags[row];
                    bool spill = (flags & (byte)CellFlags.Spilled) != 0;
                    if (!formula && !spill) continue;
                    if (spill) spilled++;
                    if ((flags & (byte)CellFlags.Held) != 0) held++;
                    else if ((flags & (byte)CellFlags.Unchecked) != 0) preview++;
                    else confirmed++;
                }
            }
        }
        return (confirmed, preview, held, spilled);
    }

    void WriteCounts(Utf8JsonWriter writer, (long Confirmed, long Preview, long Held, long Spilled) counts)
    {
        writer.WriteNumber("confirmed"u8, counts.Confirmed);
        writer.WriteNumber("preview"u8, counts.Preview);
        writer.WriteNumber("held"u8, counts.Held);
        writer.WriteNumber("spilled"u8, counts.Spilled);
        writer.WriteStartArray("notCalculated"u8);
        foreach (string name in Workbook.NotCalculated) writer.WriteStringValue(name);
        writer.WriteEndArray();
    }
}
