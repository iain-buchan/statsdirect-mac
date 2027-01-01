using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// The session: a workbook opened with the cells its reader found, then changed by the page's requests. These tests
/// speak to it as the app does, in JSON, and read its replies.
/// </summary>
static class SessionTests
{
    public static void All()
    {
        T.Run("dates and times as the worksheet holds them, beside the page", DateTexts);
        T.Run("a session: opening a workbook", Opening);
        T.Run("a session: partly saved results are compared before recalculation can replace them", PartialResults);
        T.Run("a session: the page's edits", Edits);
        T.Run("a session: an edit says how its formula is read", EditKinds);
        T.Run("a session: results in a column go to the page as one block", Blocks);
        T.Run("a session: requests it cannot read change nothing", BadRequests);
        T.Run("a session: reading back, and releasing holds", ReadingBack);
        T.Run("a session: a hold comes back with the formula it lay on", HoldsComeBack);
        T.Run("a session: a formula that comes back is all that it was", FormulasComeBack);
        T.Run("a session: the empty cells that an array formula may yet fill", RoomsForThePage);
        T.Run("a session from the reader's JSON", FromJson);
        T.Run("a session: empty text in a file, and a saved empty result", EmptyText);
        T.Run("a session: rows and columns put in and taken out, taken back and made again", Lines);
        T.Run("a session: worksheets renamed, added, taken out, put back and deleted", SheetRequests);
        T.Run("a session: worksheet lists it cannot follow change nothing", BadSheetRequests);
        T.Run("a session: the texts of its formulas", FormulaTexts);
        T.Run("a session: hidden rows and filters, as the page tells them and as the file has them", HiddenRows);
        T.Run("a session: which array has its cells back when an edit is taken back", Holders);
    }

    static JsonElement Ask(FormulaSession session, string request)
    {
        var reply = new ArrayBufferWriter<byte>();
        session.Handle(Encoding.UTF8.GetBytes(request), reply);
        using var document = JsonDocument.Parse(reply.WrittenMemory);
        return document.RootElement.Clone();
    }

    /// <summary>
    /// The cell of a reply, or an undefined element when the reply does not have it. A cell that came in a block is
    /// given as the object it would have been alone, so that a test need not know which way it came.
    /// </summary>
    static JsonElement Cell(JsonElement reply, int sheet, int row, int col)
    {
        foreach (var cell in reply.GetProperty("cells").EnumerateArray())
            if (cell.GetProperty("s").GetInt32() == sheet && cell.GetProperty("r").GetInt32() == row && cell.GetProperty("c").GetInt32() == col) return cell;
        if (!reply.TryGetProperty("blocks", out var blocks)) return default;
        foreach (var block in blocks.EnumerateArray())
        {
            int first = block.GetProperty("r").GetInt32(), at = row - first;
            if (block.GetProperty("s").GetInt32() != sheet || block.GetProperty("c").GetInt32() != col || at < 0 || at >= block.GetProperty("n").GetInt32()) continue;
            var text = new StringBuilder().Append(CultureInfo.InvariantCulture, $"{{\"s\":{sheet},\"r\":{row},\"c\":{col}");
            // The value: from the list of values, or from the numbers' bytes unless the cell is among those that are not numbers.
            JsonElement value = default;
            if (block.TryGetProperty("v", out var values)) value = values[at];
            else if (block.TryGetProperty("x", out var others))
                for (int i = 0; i + 1 < others.GetArrayLength(); i += 2)
                    if (others[i].GetInt32() == at) value = others[i + 1];
            switch (value.ValueKind)
            {
                case JsonValueKind.Undefined:
                    double number = BinaryPrimitives.ReadDoubleLittleEndian(block.GetProperty("d").GetBytesFromBase64().AsSpan(at * sizeof(double)));
                    text.Append(",\"n\":").Append(number.ToString("R", CultureInfo.InvariantCulture));
                    break;
                case JsonValueKind.Number: text.Append(",\"n\":").Append(value.GetRawText()); break;
                case JsonValueKind.String: text.Append(",\"t\":").Append(value.GetRawText()); break;
                case JsonValueKind.True or JsonValueKind.False: text.Append(",\"b\":").Append(value.GetRawText()); break;
                case JsonValueKind.Object: text.Append(",\"e\":").Append(value.GetProperty("e").GetRawText()); break;
            }
            foreach (string mark in Marks)
                if (block.TryGetProperty(mark, out var stretches))
                    for (int i = 0; i + 1 < stretches.GetArrayLength(); i += 2)
                        if (at >= stretches[i].GetInt32() && at <= stretches[i + 1].GetInt32()) text.Append(",\"").Append(mark).Append("\":true");
            using var document = JsonDocument.Parse(text.Append('}').ToString());
            return document.RootElement.Clone();
        }
        return default;
    }

    static readonly string[] Marks = ["preview", "held", "spill"];

    /// <summary>The block of a reply that holds the cell, or an undefined element.</summary>
    static JsonElement Block(JsonElement reply, int sheet, int row, int col)
    {
        if (reply.TryGetProperty("blocks", out var blocks))
            foreach (var block in blocks.EnumerateArray())
            {
                int at = row - block.GetProperty("r").GetInt32();
                if (block.GetProperty("s").GetInt32() == sheet && block.GetProperty("c").GetInt32() == col && at >= 0 && at < block.GetProperty("n").GetInt32()) return block;
            }
        return default;
    }

    /// <summary>How many results a reply lists, one by one and in blocks, and how many of them in blocks.</summary>
    static (int All, int InBlocks) Listed(JsonElement reply)
    {
        int alone = reply.GetProperty("cells").GetArrayLength(), together = 0;
        if (reply.TryGetProperty("blocks", out var blocks))
            foreach (var block in blocks.EnumerateArray())
            {
                int n = block.GetProperty("n").GetInt32();
                T.True(n >= 8, "a block holds eight results or more");
                // One form or the other, and as many values as it says.
                bool bytes = block.TryGetProperty("d", out var d), list = block.TryGetProperty("v", out var v);
                T.True(bytes != list, "a block gives its values as bytes or as a list, not both");
                if (bytes) T.Same(d.GetBytesFromBase64().Length, n * sizeof(double), "eight bytes for each cell of the block");
                else T.Same(v.GetArrayLength(), n, "a value for each cell of the block");
                if (list) T.True(!block.TryGetProperty("x", out _), "a list of values names no exceptions");
                together += n;
            }
        return (alone + together, together);
    }

    static bool Has(JsonElement cell, string mark) => cell.ValueKind == JsonValueKind.Object && cell.TryGetProperty(mark, out var value) && value.ValueKind == JsonValueKind.True;

    static void Number(JsonElement reply, int sheet, int row, int col, double expected, string what)
    {
        var cell = Cell(reply, sheet, row, col);
        T.True(cell.ValueKind == JsonValueKind.Object && cell.TryGetProperty("n", out _), what + ": the reply has no number there");
        T.Same(cell.GetProperty("n").GetDouble(), expected, what);
    }

    // ---- dates and times ----

    static void DateTexts()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "reference-dates.txt");
        int lines = 0, dates = 0, durations = 0;
        foreach (string line in File.ReadLines(path))
        {
            if (line.Length == 0) continue;
            string[] parts = line.Split('\t');
            string text = JsonSerializer.Deserialize<string>(parts[0])!;
            Compare(DateSerial.TryFromSheetText(text, false, out double serial), serial, parts[1], text, "counting from 1900");
            Compare(DateSerial.TryFromSheetText(text, true, out serial), serial, parts[2], text, "counting from 1904");
            Compare(DateSerial.TryDurationDays(text, out double days), days, parts[3], text, "as a duration");
            if (parts[1] != "null") dates++;
            if (parts[3] != "null") durations++;
            lines++;
        }
        T.True(lines > 700 && dates > 300 && durations > 250, $"the reference list is short: {lines} texts, {dates} dates, {durations} durations");
        T.Note($"{lines} texts as the page reads them: {dates} dates and {durations} times or durations, the same to the last bit");

        static void Compare(bool read, double value, string expected, string text, string how)
        {
            T.Checks++;
            if (expected == "null")
            {
                if (read) throw new Failed($"\"{text}\" {how}: the page says it is not one, here {value.ToString("R", CultureInfo.InvariantCulture)}");
                return;
            }
            double wanted = double.Parse(expected, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (!read) throw new Failed($"\"{text}\" {how}: the page says {expected}, here it is not one");
            if (BitConverter.DoubleToInt64Bits(value) != BitConverter.DoubleToInt64Bits(wanted))
                throw new Failed($"\"{text}\" {how}: the page says {expected}, here {value.ToString("R", CultureInfo.InvariantCulture)}");
        }
    }

    // ---- rows, columns and worksheets ----

    static string Raw(FormulaSession session, string request)
    {
        var reply = new ArrayBufferWriter<byte>();
        session.Handle(Encoding.UTF8.GetBytes(request), reply);
        return Encoding.UTF8.GetString(reply.WrittenSpan);
    }

    /// <summary>All that a session shows of its workbook: the worksheets, every formula's text, every result and its marks, and the cells.</summary>
    static string Picture(FormulaSession session)
    {
        var text = new StringBuilder();
        foreach (var sheet in session.Workbook.Sheets) text.Append(sheet.Index).Append(' ').Append(sheet.Name).Append('\n');
        text.Append(Raw(session, """{"action":"formulas"}""")).Append('\n');
        string all = Raw(session, """{"action":"all"}""");
        // The reply ends with the time it took, which is not the workbook's.
        text.Append(all[..all.LastIndexOf(",\"ms\":", StringComparison.Ordinal)]).Append('\n');
        foreach (var sheet in session.Workbook.Sheets)
            text.Append(Raw(session, $"{{\"action\":\"window\",\"sheet\":{sheet.Index},\"row\":0,\"col\":0,\"rows\":12,\"cols\":6}}")).Append('\n');
        return text.ToString();
    }

    static string Order(Workbook book) => string.Join(", ", book.Sheets.Select(s => s.Index + " " + s.Name));

    /// <summary>The text of the formula in a cell, from the reply to "formulas"; null when the cell is not listed.</summary>
    static string? FormulaAt(JsonElement formulas, int sheet, int col, int row)
    {
        foreach (var formula in formulas.GetProperty("formulas").EnumerateArray())
            if (formula[0].GetInt32() == sheet && formula[1].GetInt32() == col && formula[2].GetInt32() == row) return formula[3].GetString();
        return null;
    }

    /// <summary>The request is answered with an error alone, and the session is as it was.</summary>
    static void Refused(FormulaSession session, string request, string picture)
    {
        long changes = session.Changes;
        var reply = Ask(session, request);
        T.True(reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("error", out var error) && error.GetString()!.Length > 0,
            "an error is the whole reply to: " + request);
        T.True(Picture(session) == picture, "nothing was changed by: " + request);
        T.Same(session.Changes, changes, "no change was counted for: " + request);
    }

    static void Done(JsonElement reply, string what) =>
        T.True(reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("ok", out var ok) && ok.GetBoolean(),
            what + (reply.TryGetProperty("error", out var error) ? ": " + error.GetString() : ""));

    static void Holders()
    {
        var builder = new FormulaSession.Builder();
        builder.AddSheet("Home"); builder.AddSheet("Data");
        var session = builder.Finish();
        string Arrays(JsonElement reply) => reply.TryGetProperty("arrays", out var arrays) ? arrays.GetRawText() : "none";
        JsonElement Sent(string request, string what) { var reply = Ask(session, request); Done(reply, what); return reply; }
        const string b1 = "[1,1,0,0,null,null,\"=SEQUENCE(4,1,31)\",\"d\"]", a2 = "[1,0,1,0,null,null,\"=SEQUENCE(1,4,51)\",\"d\"]";
        Sent($$"""{"action":"edit","cells":[{{b1}}]}""", "B1 entered");
        T.Same(Arrays(Sent($$"""{"action":"edit","cells":[{{a2}}]}""", "A2 entered")), "[[1,1,0,1,4,0,1]]", "B1 fills its cells, and A2 wants one of them");
        T.Same(Arrays(Sent("""{"action":"edit","cells":[[1,1,0,0]]}""", "B1 cleared")), "[[1,0,1,4,1]]", "A2 fills them now");
        long changes = session.Changes;
        T.Same(Arrays(Sent($$"""{"action":"edit","cells":[{{b1}}],"holders":[[1,1,0,1,4]]}""", "taken back")), "[[1,1,0,1,4,0,1]]", "B1 has them again");
        T.Same(session.Changes, changes + 1, "one change");
        T.Same(Arrays(Sent("""{"action":"edit","cells":[],"holders":[[1,0,1,4,1]]}""", "without a cell")), "[[1,0,1,4,1,1,0]]", "and A2, asked for alone");
        T.Same(Arrays(Sent("""{"action":"edit","cells":[],"holders":[[1,0,1,4,1],[1,5,5,2,2],[0,0,0,1,3]]}""", "arrays that are not there")), "[[1,0,1,4,1,1,0]]", "are passed over");
        T.Same(Arrays(Sent("""{"action":"edit","cells":[],"holders":[]}""", "nobody")), "[[1,0,1,4,1,1,0]]", "nothing changes hands");
        T.Same(Arrays(Sent("""{"action":"edit","cells":[[1,1,1,1,7]],"holders":[[1,1,0,1,4]]}""", "a number in the way")), "none", "neither has room");
        string picture = Picture(session);
        foreach (string request in new[]
        {
            """{"action":"edit","cells":[],"holders":7}""",
            """{"action":"edit","cells":[],"holders":[7]}""",
            """{"action":"edit","cells":[],"holders":[[1,1,0,1]]}""",
            """{"action":"edit","cells":[],"holders":[[1,1,0,1,4,0]]}""",
            """{"action":"edit","cells":[],"holders":[[1,1,0,1,"4"]]}""",
            """{"action":"edit","cells":[],"holders":[[1,1,0,1.5,4]]}""",
            """{"action":"edit","cells":[[1,5,5,1,3]],"holders":[[2,1,0,1,4]]}""",
            """{"action":"edit","cells":[[1,5,5,1,3]],"holders":[[-1,1,0,1,4]]}""",
            """{"action":"edit","cells":[[1,5,5,1,3]],"holders":[[1,1,0,0,4]]}""",
            """{"action":"edit","cells":[[1,5,5,1,3]],"holders":[[1,1,-1,1,4]]}""",
            """{"action":"edit","cells":[[1,5,5,1,3]],"holders":[[1,16383,0,2,1]]}""",
            """{"action":"edit","cells":[[1,5,5,1,3]],"holders":[[1,1,1048575,1,2]]}""",
            """{"action":"edit","cells":[[1,5,5,1,3]],"holders":[[1,0,0,16384,1048576]]}""",
            """{"action":"lines","sheet":1,"of":"rows","put":true,"at":0,"count":1,"how":"new","holders":[[1,1,0,1,4]]}""",
        }) Refused(session, request, picture);
    }

    static void Lines()
    {
        var session = Small();
        var book = session.Workbook;
        var data = book.Sheets[DataSheet];
        string first = Picture(session);

        // Two rows put in above everything on Data: the cells move down, and every formula reads the cells it read.
        string rowsIn = """{"action":"lines","sheet":1,"of":"rows","put":true,"at":0,"count":2,"how":"new"}""";
        Done(Ask(session, rowsIn), "two rows are put in");
        T.Same(data.GetNumber(2, 0), 1.0, "A1 is A3 now");
        T.Same(data.GetNumber(2, 2), 15.0, "and C1 is C3, with its result");
        T.True(data.GetState(3, 2).Held, "the result on hold moved with its cell, and is still on hold");
        var texts = Ask(session, """{"action":"formulas"}""");
        T.Same(texts.GetProperty("count").GetInt32(), 6, "six formula cells, as before");
        T.Same(FormulaAt(texts, DataSheet, 2, 2), "SUM(A3:A7)", "the sum reads the rows its cells are in now");
        T.Same(FormulaAt(texts, DataSheet, 2, 0), null, "and is no longer where it was");
        T.Same(FormulaAt(texts, SummarySheet, 0, 0), "Data!C3*Rate", "the formula on the other worksheet follows");
        T.Same(session.Changes, 1L, "the change is counted");

        // An edit after the move names the cell where it is now.
        var reply = Ask(session, """{"action":"edit","cells":[[1,0,2,1,10]]}""");
        Number(reply, DataSheet, 2, 2, 24, "C3 after A3 = 10");
        Number(reply, SummarySheet, 0, 0, 12, "Summary!A1 follows C3");

        // Taken back, the page names the change as it was made. Naming another one changes nothing.
        string moved = Picture(session);
        string[] wrong =
        [
            """{"action":"lines","sheet":1,"of":"rows","put":true,"at":1,"count":2,"how":"undo"}""",
            """{"action":"lines","sheet":1,"of":"rows","put":true,"at":0,"count":3,"how":"undo"}""",
            """{"action":"lines","sheet":1,"of":"rows","put":false,"at":0,"count":2,"how":"undo"}""",
            """{"action":"lines","sheet":1,"of":"columns","put":true,"at":0,"count":2,"how":"undo"}""",
            // The other worksheet has nothing to take back, and nothing was taken back that could be made again.
            """{"action":"lines","sheet":0,"of":"rows","put":true,"at":0,"count":2,"how":"undo"}""",
            """{"action":"lines","sheet":1,"of":"rows","put":true,"at":0,"count":2,"how":"redo"}""",
            // Requests that cannot be read, or that the engine refuses.
            """{"action":"lines","sheet":1,"put":true,"at":0,"count":2,"how":"new"}""",
            """{"action":"lines","sheet":1,"of":"cells","put":true,"at":0,"count":2,"how":"new"}""",
            """{"action":"lines","sheet":1,"of":"rows","at":0,"count":2,"how":"new"}""",
            """{"action":"lines","sheet":1,"of":"rows","put":1,"at":0,"count":2,"how":"new"}""",
            """{"action":"lines","sheet":1,"of":"rows","put":true,"at":0,"count":2}""",
            """{"action":"lines","sheet":1,"of":"rows","put":true,"at":0,"count":2,"how":"again"}""",
            """{"action":"lines","sheet":2,"of":"rows","put":true,"at":0,"count":2,"how":"new"}""",
            """{"action":"lines","sheet":-1,"of":"rows","put":true,"at":0,"count":2,"how":"new"}""",
            """{"action":"lines","sheet":1,"of":"rows","put":true,"at":0.5,"count":2,"how":"new"}""",
            """{"action":"lines","sheet":1,"of":"rows","put":true,"at":"0","count":2,"how":"new"}""",
            """{"action":"lines","sheet":1,"of":"rows","put":true,"at":0,"how":"new"}""",
            """{"action":"lines","sheet":1,"of":"rows","put":true,"at":0,"count":0,"how":"new"}""",
            """{"action":"lines","sheet":1,"of":"rows","put":true,"at":-1,"count":1,"how":"new"}""",
            """{"action":"lines","sheet":1,"of":"rows","put":false,"at":1048576,"count":1,"how":"new"}""",
            """{"action":"lines","sheet":1,"of":"columns","put":true,"at":16384,"count":1,"how":"new"}""",
            """{"action":"lines","sheet":1,"of":"columns","put":false,"at":16000,"count":1000,"how":"new"}""",
        ];
        foreach (string request in wrong) Refused(session, request, moved);

        string rowsBack = rowsIn.Replace("\"new\"", "\"undo\""), rowsAgain = rowsIn.Replace("\"new\"", "\"redo\"");
        reply = Ask(session, rowsBack);
        Done(reply, "the rows are taken back");
        T.Same(data.GetNumber(0, 0), 10.0, "the edit stays, in the cell where it is now");
        T.Same(data.GetNumber(0, 2), 24.0, "and so does its result");
        T.Same(FormulaAt(Ask(session, """{"action":"formulas"}"""), DataSheet, 2, 0), "SUM(A1:A5)", "the sum reads as it did");
        Refused(session, rowsBack, Picture(session));
        Done(Ask(session, rowsAgain), "and made again");
        T.True(Picture(session) == moved, "made again, the workbook is as it was after the change and the edit");
        Refused(session, rowsAgain, moved);
        Done(Ask(session, rowsBack), "taken back once more");
        Done(Ask(session, """{"action":"edit","cells":[[1,0,0,1,1]]}"""), "the edit put right");
        T.True(Picture(session) == first, "with the edit put right too, the workbook is as it was opened");

        // A new change ends what could be made again.
        Done(Ask(session, """{"action":"lines","sheet":0,"of":"columns","put":true,"at":0,"count":1,"how":"new"}"""), "a column put in on the other worksheet");
        T.Same(FormulaAt(Ask(session, """{"action":"formulas"}"""), SummarySheet, 1, 0), "Data!C1*Rate", "its formula moved one column to the right");
        Done(Ask(session, """{"action":"lines","sheet":1,"of":"rows","put":true,"at":5,"count":1,"how":"new"}"""), "a row put in below the data");
        Refused(session, rowsAgain, Picture(session));
        // Each worksheet has its own list: the two are taken back in either order.
        Done(Ask(session, """{"action":"lines","sheet":0,"of":"columns","put":true,"at":0,"count":1,"how":"undo"}"""), "the column taken back first");
        Done(Ask(session, """{"action":"lines","sheet":1,"of":"rows","put":true,"at":5,"count":1,"how":"undo"}"""), "then the row");
        T.True(Picture(session) == first, "both taken back, the workbook is as it was opened");

        // A column taken out: the formulas that read it have lost their cells; taken back, they read as they did.
        string columnOut = """{"action":"lines","sheet":1,"of":"columns","put":false,"at":1,"count":1,"how":"new"}""";
        reply = Ask(session, columnOut);
        Done(reply, "column B is taken out");
        texts = Ask(session, """{"action":"formulas"}""");
        T.Same(FormulaAt(texts, DataSheet, 1, 0), "SUM(A1:A5)", "the sum is in column B now");
        T.Same(FormulaAt(texts, DataSheet, 1, 2), "#REF!+1", "a formula that read the column");
        T.Same(FormulaAt(texts, SummarySheet, 0, 0), "Data!B1*Rate", "the formula on the other worksheet");
        var lost = Cell(reply, DataSheet, 2, 1);
        T.True(lost.ValueKind == JsonValueKind.Object && lost.TryGetProperty("e", out var e) && e.GetString() == "#REF!", "the reply gives #REF! for it");
        T.Same(data.GetNumber(0, 1), 15.0, "the sum kept its result");
        Done(Ask(session, columnOut.Replace("\"new\"", "\"undo\"")), "the column is taken back");
        T.True(Picture(session) == first, "and the workbook is as it was opened: values, formulas and what is on hold");
        T.Same(session.Changes, 12L, "every request that changed the workbook was counted, and no other");
    }

    static void SheetRequests()
    {
        var session = Small();
        var book = session.Workbook;
        string first = Picture(session);

        // A rename: the list as it is, with the new name.
        var reply = Ask(session, """{"action":"sheets","list":[[0,"Summary"],[1,"Figures"]]}""");
        Done(reply, "a worksheet is renamed");
        T.Same(Order(book), "0 Summary, 1 Figures", "the worksheets after the rename");
        var texts = Ask(session, """{"action":"formulas"}""");
        T.Same(FormulaAt(texts, SummarySheet, 0, 0), "Figures!C1*Rate", "the formula that reads it names it so");
        T.Same(book.Sheets[SummarySheet].GetNumber(0, 0), 7.5, "with its result as it was");
        T.Same(session.Changes, 1L, "the rename is counted");
        Done(Ask(session, """{"action":"sheets","list":[[0,"Summary"],[1,"Data"]]}"""), "renamed back");
        T.True(Picture(session) == first, "renamed back, the workbook is as it was opened");
        // The list as it stands asks for nothing.
        reply = Ask(session, """{"action":"sheets","list":[[0,"Summary"],[1,"Data"]],"gone":[]}""");
        Done(reply, "the same list again");
        T.Same(reply.GetProperty("calculated").GetInt32(), 0, "nothing is worked out for a list that changes nothing");
        T.True(Picture(session) == first, "and nothing changes");

        // A worksheet added between the two: a number the session has not seen is a new, empty worksheet.
        string three = """{"action":"sheets","list":[[0,"Summary"],[7,"Sheet 3"],[1,"Data"]]}""", two = """{"action":"sheets","list":[[0,"Summary"],[1,"Data"]]}""";
        Done(Ask(session, three), "a worksheet is added");
        T.Same(Order(book), "0 Summary, 1 Sheet 3, 2 Data", "the worksheets after the adding");
        // It is edited under its place in the list, and so is the worksheet that moved up behind it.
        reply = Ask(session, """{"action":"edit","cells":[[1,0,0,0,null,null,"=Data!C1+1","o"],[1,1,0,1,5],[2,0,0,1,2]]}""");
        Number(reply, 1, 0, 0, 17, "'Sheet 3'!A1 = Data!C1 + 1, with Data!A1 = 2");
        Number(reply, SummarySheet, 0, 0, 8, "Summary!A1 follows Data, which is the third worksheet now");
        string withThree = Picture(session);

        // The page takes the adding back: the number is missing from the list, and the worksheet is kept.
        reply = Ask(session, two);
        Done(reply, "the adding is taken back");
        T.Same(Order(book), "0 Summary, 1 Data", "the worksheets without it");
        T.Same(book.SheetsTakenOut.Count, 1, "it is kept for its return");
        // Meanwhile an edit that what comes back must follow.
        Number(Ask(session, """{"action":"edit","cells":[[1,0,0,1,3]]}"""), DataSheet, 0, 2, 17, "Data!C1 with A1 = 3");
        // The page makes the adding again: the number returns, and with it the worksheet and all it held.
        reply = Ask(session, three);
        Done(reply, "the adding is made again");
        T.Same(Order(book), "0 Summary, 1 Sheet 3, 2 Data", "the worksheets with it");
        Number(reply, 1, 0, 0, 18, "its formula has followed what happened meanwhile");
        T.Same(book.Sheets[1].GetNumber(0, 1), 5.0, "and its values are there");
        T.Same(book.SheetsTakenOut.Count, 0, "nothing is kept any more");
        Done(Ask(session, """{"action":"edit","cells":[[2,0,0,1,2]]}"""), "the edit put right");
        T.True(Picture(session) == withThree, "with the edit put right, the workbook is as it was with three worksheets");

        // A rename and an arrival in one list: the renames first, so that a name is free for the worksheet that takes it.
        Done(Ask(session, two), "taken out again");
        Done(Ask(session, """{"action":"sheets","list":[[0,"Sums"],[7,"Sheet 3"],[1,"Data"],[8,"Summary"]]}"""), "one renamed, one back, one new under the old name");
        T.Same(Order(book), "0 Sums, 1 Sheet 3, 2 Data, 3 Summary", "the four worksheets");
        Done(Ask(session, """{"action":"sheets","list":[[0,"Sums"],[7,"Sheet 3"],[1,"Data"]]}"""), "the new one out");
        Done(Ask(session, """{"action":"sheets","list":[[0,"Summary"],[7,"Sheet 3"],[1,"Data"]]}"""), "the first renamed back");
        T.True(Picture(session) == withThree, "and the workbook is as it was with three worksheets");
        // While its name is taken, the one that is out cannot come back.
        Refused(session, """{"action":"sheets","list":[[0,"Summary"],[7,"Sheet 3"],[1,"Data"],[8,"Summary"]]}""", withThree);

        // Deleted for good: the page says which number is gone. The worksheet that was out goes with it.
        reply = Ask(session, """{"action":"sheets","list":[[0,"Summary"],[7,"Sheet 3"]],"gone":[1]}""");
        Done(reply, "a worksheet is deleted");
        T.Same(Order(book), "0 Summary, 1 Sheet 3", "the worksheets that are left");
        texts = Ask(session, """{"action":"formulas"}""");
        T.Same(texts.GetProperty("count").GetInt32(), 2, "the formulas that are left");
        T.Same(FormulaAt(texts, SummarySheet, 0, 0), "#REF!C1*Rate", "a formula that read the deleted worksheet");
        T.Same(FormulaAt(texts, 1, 0, 0), "#REF!C1+1", "and the other");
        var lost = Cell(reply, SummarySheet, 0, 0);
        T.True(lost.ValueKind == JsonValueKind.Object && lost.TryGetProperty("e", out var e) && e.GetString() == "#REF!", "the reply gives #REF! for it");
        T.Same(book.SheetsTakenOut.Count, 0, "the worksheet that was out is not kept either");
        // Neither number comes back, as the worksheet it was or as a new one.
        string left = Picture(session);
        Refused(session, """{"action":"sheets","list":[[0,"Summary"],[7,"Sheet 3"],[1,"Data"]]}""", left);
        Refused(session, """{"action":"sheets","list":[[0,"Summary"],[7,"Sheet 3"],[8,"Other"]]}""", left);
        // Nor does the one that was out come back under its own name, once that name is free.
        Refused(session, """{"action":"sheets","list":[[0,"Sums"],[7,"Sheet 3"],[8,"Summary"]]}""", left);
        // A new number is a new worksheet, and may have the name of the deleted one: the formulas stay as they read.
        Done(Ask(session, """{"action":"sheets","list":[[0,"Summary"],[7,"Sheet 3"],[9,"Data"]]}"""), "a new worksheet with the old name");
        T.Same(FormulaAt(Ask(session, """{"action":"formulas"}"""), SummarySheet, 0, 0), "#REF!C1*Rate", "the formula still reads #REF!");
    }

    static void BadSheetRequests()
    {
        // Three worksheets, and a fourth that was added and is out.
        var session = Small();
        Done(Ask(session, """{"action":"sheets","list":[[0,"Summary"],[2,"Sheet 3"],[1,"Data"],[3,"Sheet 4"]]}"""), "two worksheets are added");
        Done(Ask(session, """{"action":"sheets","list":[[0,"Summary"],[2,"Sheet 3"],[1,"Data"]]}"""), "and one of them taken out");
        string picture = Picture(session);
        string[] bad =
        [
            """{"action":"sheets"}""",
            """{"action":"sheets","list":7}""",
            """{"action":"sheets","list":[]}""",
            """{"action":"sheets","list":[0,"Summary"]}""",
            """{"action":"sheets","list":[[0],[2,"Sheet 3"],[1,"Data"]]}""",
            """{"action":"sheets","list":[["Summary",0],[2,"Sheet 3"],[1,"Data"]]}""",
            """{"action":"sheets","list":[[0,"Summary",1],[2,"Sheet 3"],[1,"Data"]]}""",
            """{"action":"sheets","list":[[0.5,"Summary"],[2,"Sheet 3"],[1,"Data"]]}""",
            """{"action":"sheets","list":[[0,"Summary"],[2,7],[1,"Data"]]}""",
            // One number twice; one name twice, whatever its capitals; names that cannot be.
            """{"action":"sheets","list":[[0,"Summary"],[0,"Sheet 3"],[1,"Data"]]}""",
            """{"action":"sheets","list":[[0,"Summary"],[2,"summary"],[1,"Data"]]}""",
            """{"action":"sheets","list":[[0,"Summary"],[2,"a:b"],[1,"Data"]]}""",
            """{"action":"sheets","list":[[0,"Summary"],[2,""],[1,"Data"]]}""",
            """{"action":"sheets","list":[[0,"Summary"],[2,"'quoted'"],[1,"Data"]]}""",
            """{"action":"sheets","list":[[0,"Summary"],[2,"A name of more than thirty-one characters"],[1,"Data"]]}""",
            // Places changed; names changed with each other; none of the workbook's worksheets left.
            """{"action":"sheets","list":[[2,"Sheet 3"],[0,"Summary"],[1,"Data"]]}""",
            """{"action":"sheets","list":[[0,"Summary"],[1,"Data"],[2,"Sheet 3"]]}""",
            """{"action":"sheets","list":[[0,"Data"],[2,"Sheet 3"],[1,"Summary"]]}""",
            """{"action":"sheets","list":[[5,"New"],[6,"Newer"]]}""",
            """{"action":"sheets","list":[[3,"Sheet 4"]]}""",
            // The one that is out: under another name, or while its name is taken.
            """{"action":"sheets","list":[[0,"Summary"],[2,"Sheet 3"],[1,"Data"],[3,"Other"]]}""",
            """{"action":"sheets","list":[[0,"Summary"],[2,"Sheet 4"],[1,"Data"],[3,"Sheet 4"]]}""",
            // Gone for good: in the list as well, never there, out at the time, twice, with another that only leaves,
            // with one that comes back, and not a list of whole numbers.
            """{"action":"sheets","list":[[0,"Summary"],[2,"Sheet 3"],[1,"Data"]],"gone":[1]}""",
            """{"action":"sheets","list":[[0,"Summary"],[2,"Sheet 3"],[1,"Data"]],"gone":[9]}""",
            """{"action":"sheets","list":[[0,"Summary"],[2,"Sheet 3"],[1,"Data"]],"gone":[3]}""",
            """{"action":"sheets","list":[[0,"Summary"],[2,"Sheet 3"]],"gone":[1,1]}""",
            """{"action":"sheets","list":[[0,"Summary"]],"gone":[1]}""",
            """{"action":"sheets","list":[[0,"Summary"],[2,"Sheet 3"],[3,"Sheet 4"]],"gone":[1]}""",
            """{"action":"sheets","list":[[0,"Summary"],[2,"Sheet 3"]],"gone":"1"}""",
            """{"action":"sheets","list":[[0,"Summary"],[2,"Sheet 3"]],"gone":[1.5]}""",
            """{"action":"sheets","list":[[0,"Summary"],[2,"Sheet 3"]],"gone":["1"]}""",
        ];
        foreach (string request in bad) Refused(session, request, picture);
        // And the session still follows a list that it can.
        Done(Ask(session, """{"action":"sheets","list":[[0,"Summary"],[2,"Sheet 3"],[1,"Data"],[3,"Sheet 4"]]}"""), "the worksheet that was out comes back after all that");
        T.Same(Order(session.Workbook), "0 Summary, 1 Sheet 3, 2 Data, 3 Sheet 4", "the worksheets at the end");
    }

    static void FormulaTexts()
    {
        var session = Small();
        var texts = Ask(session, """{"action":"formulas"}""");
        T.Same(texts.GetProperty("count").GetInt32(), 6, "how many formula cells there are");
        T.Same(texts.GetProperty("formulas").GetArrayLength(), 6, "each is listed");
        T.Same(FormulaAt(texts, SummarySheet, 0, 0), "Data!C1*Rate", "Summary!A1");
        T.Same(FormulaAt(texts, DataSheet, 2, 0), "SUM(A1:A5)", "Data!C1");
        T.Same(FormulaAt(texts, DataSheet, 2, 4), "YEAR(B1)", "Data!C5, without the sign it was entered with");
        T.Same(FormulaAt(texts, DataSheet, 0, 0), null, "a cell that holds a number is not listed");
        var some = Ask(session, """{"action":"formulas","limit":2}""");
        T.Same(some.GetProperty("formulas").GetArrayLength(), 2, "no more than were asked for");
        T.Same(some.GetProperty("count").GetInt32(), 6, "with the count of them all");
        T.Same(Ask(session, """{"action":"formulas","limit":0}""").GetProperty("formulas").GetArrayLength(), 0, "none, when none are asked for");
        // A formula typed in is listed as it reads; the cells an array formula fills are not formulas.
        Done(Ask(session, """{"action":"edit","cells":[[0,2,0,0,null,null,"=Data!A1:A3*2","d"]]}"""), "an array formula is entered");
        texts = Ask(session, """{"action":"formulas"}""");
        T.Same(FormulaAt(texts, SummarySheet, 2, 0), "Data!A1:A3*2", "the array formula in its cell");
        T.Same(FormulaAt(texts, SummarySheet, 2, 1), null, "no text in a cell that it fills");
        T.Same(texts.GetProperty("count").GetInt32(), 7, "seven formula cells now");
        T.Same(session.Changes, 1L, "asking for the texts changes nothing");
        string picture = Picture(session);
        Refused(session, """{"action":"formulas","limit":-1}""", picture);
        Refused(session, """{"action":"formulas","limit":1000001}""", picture);
        Refused(session, """{"action":"formulas","limit":"all"}""", picture);
    }

    // ---- a small workbook, as the reader would hand it over ----

    /// <summary>
    /// Data: A1:A5 are 1 to 5; B1 a date, B2 a time, B3 text, B4 TRUE, B5 #N/A; C1:C5 formulas, of which C2's saved
    /// result is wrong and C3 came without one. Summary: A1 reads Data and the name Rate.
    /// </summary>
    static FormulaSession Small()
    {
        var builder = new FormulaSession.Builder();
        var summary = builder.AddSheet("Summary");      // first, so that its formula names a sheet that comes later
        var data = builder.AddSheet("Data");
        builder.DefineName("Rate", "=0.5");
        builder.AddCell(summary, 0, 0, 1, 7.5, null, "Data!C1*Rate");
        for (int i = 0; i < 5; i++) builder.AddCell(data, i, 0, 1, i + 1, null, null);
        builder.AddCell(data, 0, 1, 3, double.NaN, "2026-01-05", null);
        builder.AddCell(data, 1, 1, 4, double.NaN, "10:30:00", null);
        builder.AddCell(data, 2, 1, 2, double.NaN, "abc", null);
        builder.AddCell(data, 3, 1, 5, double.NaN, "TRUE", null);
        builder.AddCell(data, 4, 1, 6, double.NaN, "#N/A", null);
        builder.AddCell(data, 0, 2, 1, 15, null, "SUM(A1:A5)");
        builder.AddCell(data, 1, 2, 1, 3, null, "A1*2");
        builder.AddCell(data, 2, 2, 0, double.NaN, null, "B1+1");
        builder.AddCell(data, 3, 2, 1, 10.5, null, "B2*24");
        builder.AddCell(data, 4, 2, 1, 2026, null, "=YEAR(B1)");
        return builder.Finish();
    }

    const int SummarySheet = 0, DataSheet = 1;

    static void Opening()
    {
        var session = Small();
        var book = session.Workbook;
        var data = book.Sheets[DataSheet];
        T.Same(session.Cells, 16, "cells loaded");
        T.Same(session.FormulaCells, 6, "formulas loaded");
        T.Same(session.SavedResults, 5, "formulas that came with a result");
        T.Same(session.Differences, 1, "saved results that differ");

        T.Same(data.GetNumber(0, 1), 46027.0, "the date 2026-01-05 is day 46027");
        T.Same(data.GetNumber(1, 1), 0.4375, "the time 10:30 is 0.4375 of a day");
        T.Same(data.GetValue(2, 1).ToString(), "abc", "text");
        T.True(data.GetValue(3, 1).IsBoolean && data.GetValue(3, 1).Boolean, "TRUE");
        T.True(data.GetValue(4, 1).IsError, "#N/A");

        T.Same(data.GetNumber(0, 2), 15.0, "C1");
        T.True(data.GetState(0, 2).Usable, "C1 agrees with the file: confirmed");
        T.Same(data.GetNumber(1, 2), 3.0, "C2 keeps the file's value");
        T.True(data.GetState(1, 2).Held, "C2 differs from the file: on hold");
        T.Same(data.GetNumber(2, 2), 46028.0, "C3 came without a result and is worked out");
        T.True(data.GetState(2, 2).Usable, "C3 is calculated here");
        T.Same(data.GetNumber(3, 2), 10.5, "C4");
        T.Same(data.GetNumber(4, 2), 2026.0, "C5");
        T.Same(book.Sheets[SummarySheet].GetNumber(0, 0), 7.5, "Summary!A1 reads a later sheet and a name");
        T.True(book.Sheets[SummarySheet].GetState(0, 0).Usable, "Summary!A1 is confirmed");

        var counts = session.Count();
        T.Same(counts.Confirmed, 5L, "confirmed results");
        T.Same(counts.Held, 1L, "results on hold");
        T.Same(counts.Preview, 0L, "results for viewing only");

        // What the page is told at opening.
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer)) session.WriteOpening(writer);
        using var opening = JsonDocument.Parse(buffer.WrittenMemory);
        T.Same(opening.RootElement.GetProperty("engine").GetString(), "csharp", "the opening names the engine");
        T.Same(opening.RootElement.GetProperty("formulas").GetInt32(), 6, "the opening counts the formulas");
        T.Same(opening.RootElement.GetProperty("held").GetInt64(), 1L, "the opening counts the holds");
        T.Same(opening.RootElement.GetProperty("differences").GetInt32(), 1, "the opening counts the differences");
    }

    static void Edits()
    {
        var session = Small();
        var data = session.Workbook.Sheets[DataSheet];

        // A number: A1 becomes 10.
        var reply = Ask(session, """{"action":"edit","cells":[[1,0,0,1,10,null,null]]}""");
        T.True(reply.GetProperty("ok").GetBoolean(), "the edit is taken");
        Number(reply, DataSheet, 0, 2, 24, "C1 after A1 = 10");
        Number(reply, SummarySheet, 0, 0, 12, "Summary!A1 follows C1");
        T.True(!Has(Cell(reply, DataSheet, 0, 2), "preview") && !Has(Cell(reply, DataSheet, 0, 2), "held"), "C1 is calculated here: no mark");
        T.True(reply.GetProperty("calculated").GetInt32() >= 2, "at least C1 and Summary!A1 were worked out");
        T.True(reply.GetProperty("ms").GetProperty("calculate").GetDouble() >= 0, "the reply times the calculation");
        // C2 is on hold with the file's value. Its input has changed, but a result on hold stays as the file had it
        // until the user releases it; the page is told so again.
        T.Same(data.GetNumber(1, 2), 3.0, "C2 keeps the file's value while on hold");
        T.True(data.GetState(1, 2).Held, "C2 stays on hold when its input changes");
        var c2 = Cell(reply, DataSheet, 1, 2);
        T.True(c2.ValueKind != JsonValueKind.Object || Has(c2, "held"), "where the reply names C2, it says that it is on hold");

        // A formula typed over the one on hold: it is the user's own, calculated here.
        reply = Ask(session, """{"action":"edit","cells":[[1,2,1,0,null,null,"=A1*3","o"]]}""");
        Number(reply, DataSheet, 1, 2, 30, "C2 = A1*3");
        T.True(!Has(Cell(reply, DataSheet, 1, 2), "held"), "a formula the user typed is not on hold");

        // A cell emptied, with only the four parts that are needed.
        reply = Ask(session, """{"action":"edit","cells":[[1,0,1,0]]}""");
        Number(reply, DataSheet, 0, 2, 22, "C1 without A2");

        // A date and a time, as the worksheet's text.
        reply = Ask(session, """{"action":"edit","cells":[[1,1,0,3,null,"2027-03-01 12:00"],[1,1,1,4,null,"1.06:00:00"]]}""");
        Number(reply, DataSheet, 2, 2, 46448.5, "C3 = B1 + 1 with the new date");
        Number(reply, DataSheet, 4, 2, 2027, "C5 = YEAR(B1)");
        Number(reply, DataSheet, 3, 2, 30, "C4 = B2 * 24 with a duration of a day and six hours");

        // Text, then an error, among the numbers.
        reply = Ask(session, """{"action":"edit","cells":[[1,0,2,2,null,"x"]]}""");
        Number(reply, DataSheet, 0, 2, 19, "SUM leaves text out");
        reply = Ask(session, """{"action":"edit","cells":[[1,0,3,6,null,"#DIV/0!"]]}""");
        T.Same(Cell(reply, DataSheet, 0, 2).GetProperty("e").GetString(), "#DIV/0!", "SUM passes an error on");
        T.Same(Cell(reply, SummarySheet, 0, 0).GetProperty("e").GetString(), "#DIV/0!", "and so does the sheet that reads it");

        // True or false, and a number that arrives as text because it is not a finite number.
        reply = Ask(session, """{"action":"edit","cells":[[1,0,3,5,null,"FALSE"],[1,0,4,1,null,"7.5"]]}""");
        Number(reply, DataSheet, 0, 2, 17.5, "SUM over 10, text, FALSE and 7.5");

        // A formula the engine cannot read is shown as not calculated, and is no error of the request.
        reply = Ask(session, """{"action":"edit","cells":[[1,3,0,0,null,null,"=SUM(A1:A5","o"]]}""");
        T.True(reply.GetProperty("ok").GetBoolean(), "an unreadable formula is still an edit");
        T.Same(Cell(reply, DataSheet, 0, 3).GetProperty("e").GetString(), "#UNSUPPORTED!", "an unreadable formula is not calculated");

        // So is a formula that is only an equals sign: the page's mark for a formula whose text is still to come.
        // The page does not send it; if it ever did, nothing would be shown as a result.
        foreach (string only in new[] { "=", "==", " " })
        {
            reply = Ask(session, $$"""{"action":"edit","cells":[[1,3,1,0,null,null,"{{only}}","o"]]}""");
            T.True(reply.GetProperty("ok").GetBoolean(), $"a formula that is only \"{only}\" is still an edit");
            T.Same(Cell(reply, DataSheet, 1, 3).GetProperty("e").GetString(), "#UNSUPPORTED!", $"a formula that is only \"{only}\" is not calculated");
            T.True(Has(Cell(reply, DataSheet, 1, 3), "preview"), $"a formula that is only \"{only}\" is for viewing only");
        }
        // A formula text with nothing in it is no formula: the cell is empty.
        long formulasBefore = session.Workbook.FormulaCellCount;
        reply = Ask(session, """{"action":"edit","cells":[[1,3,1,0,null,null,"","o"]]}""");
        T.True(reply.GetProperty("ok").GetBoolean(), "an empty formula text is still an edit");
        T.Same(session.Workbook.FormulaCellCount, formulasBefore - 1, "an empty formula text leaves no formula in the cell");
        T.True(data.GetFormula(1, 3) is null, "the cell holds no formula");

        // Many cells at once, as a paste sends them.
        var paste = new StringBuilder("""{"action":"edit","cells":[""");
        for (int i = 0; i < 2000; i++) paste.Append(i == 0 ? "" : ",").Append(CultureInfo.InvariantCulture, $"[1,5,{i},1,{i + 0.5}]");
        paste.Append(",[1,6,0,0,null,null,\"SUM(F1:F2000)\",\"o\"]]}");
        reply = Ask(session, paste.ToString());
        Number(reply, DataSheet, 0, 6, 2000 * 1999 / 2.0 + 1000, "the sum of a pasted column");
        T.Same(data.GetNumber(1999, 5), 1999.5, "the last pasted cell");
    }

    /// <summary>
    /// The same text is a different formula by the way it was entered, and only the page knows which: a formula typed
    /// today, one the file gave as an ordinary formula, or an old array formula over a range.
    /// </summary>
    static void EditKinds()
    {
        var session = Small();
        var data = session.Workbook.Sheets[DataSheet];
        const string Unsupported = "#UNSUPPORTED!";

        // =A1:A5*2 in row 3 as an ordinary formula: the cell of its own row, A3.
        var reply = Ask(session, """{"action":"edit","cells":[[1,4,2,0,null,null,"=A1:A5*2","o"]]}""");
        Number(reply, DataSheet, 2, 4, 6, "E3, an ordinary formula, reads its own row");
        T.Same(data.GetFormulaKind(2, 4), FormulaKind.Ordinary, "E3 is held as an ordinary formula");
        T.True(data.GetSpillSize(2, 4) == null, "an ordinary formula fills no other cell");
        // A total of the same: as an ordinary formula 6, as a dynamic one 30.
        reply = Ask(session, """{"action":"edit","cells":[[1,4,3,0,null,null,"=SUM(A1:A5*2)","o"],[1,4,4,0,null,null,"=SUM(A1:A5*2)","d"]]}""");
        Number(reply, DataSheet, 3, 4, 8, "E4, ordinary: A4 doubled");
        Number(reply, DataSheet, 4, 4, 30, "E5, dynamic: all five doubled");

        // As a dynamic array formula in G1 it fills five cells.
        reply = Ask(session, """{"action":"edit","cells":[[1,6,0,0,null,null,"=A1:A5*2","d"]]}""");
        Number(reply, DataSheet, 0, 6, 2, "G1");
        Number(reply, DataSheet, 4, 6, 10, "G5");
        T.Same(data.GetFormulaKind(0, 6), FormulaKind.Dynamic, "G1 is a dynamic array formula");

        // As an old array formula over I1:I3, which held plain numbers that two other formulas read.
        reply = Ask(session, """{"action":"edit","cells":[[1,8,0,1,100],[1,8,1,1,200],[1,8,2,1,300],[1,10,0,0,null,null,"=SUM(I2:I3)","o"],[1,10,1,0,null,null,"=SUM(I1:I7)","o"]]}""");
        Number(reply, DataSheet, 0, 10, 500, "K1 over the plain numbers");
        Number(reply, DataSheet, 1, 10, 600, "K2 over the plain numbers");
        reply = Ask(session, """{"action":"edit","cells":[[1,8,0,0,null,null,"=A1:A5*2","f",3,1]]}""");
        Number(reply, DataSheet, 0, 8, 2, "I1");
        Number(reply, DataSheet, 2, 8, 6, "I3: the old array formula fills its three cells and no more");
        T.True(!Has(Cell(reply, DataSheet, 2, 8), "preview") && !Has(Cell(reply, DataSheet, 2, 8), "held"), "what it fills is calculated here: no mark");
        T.True(data.IsUsable(1, 8) && data.IsUsable(2, 8), "the cells it fills may enter an analysis");
        T.True(data.GetValue(3, 8).IsEmpty, "I4 is not the formula's");
        T.Same(data.GetSpillSize(0, 8), (3, 1), "the range the old array formula fills");
        T.Same(data.GetFormulaKind(0, 8), FormulaKind.Fixed, "I1 is an old array formula");
        Number(reply, DataSheet, 0, 10, 10, "K1 follows the cells the formula took over");
        Number(reply, DataSheet, 1, 10, 12, "K2 follows them too");

        // The cell sent again as it stands, as Undo and Redo send it: nothing changes.
        reply = Ask(session, """{"action":"edit","cells":[[1,8,0,0,null,null,"=A1:A5*2","f",3,1]]}""");
        T.Same(data.GetNumber(2, 8), 6.0, "I3 after the formula was sent again");
        T.Same(data.GetNumber(0, 10), 10.0, "K1 after the formula was sent again");
        T.True(data.IsUsable(2, 8), "I3 may still enter an analysis");

        // Over a larger range than its result: the cells beyond show #N/A.
        reply = Ask(session, """{"action":"edit","cells":[[1,8,0,0,null,null,"=A1:A5*2","f",7,1]]}""");
        Number(reply, DataSheet, 4, 8, 10, "I5");
        T.Same(Cell(reply, DataSheet, 5, 8).GetProperty("e").GetString(), "#N/A", "I6 lies beyond the result");
        T.Same(Cell(reply, DataSheet, 1, 10).GetProperty("e").GetString(), "#N/A", "K2 reads the #N/A");
        Number(reply, DataSheet, 0, 10, 10, "K1 reads I2:I3 as before");

        // Back to three rows: the four cells below are empty again.
        reply = Ask(session, """{"action":"edit","cells":[[1,8,0,0,null,null,"=A1:A5*2","f",3,1]]}""");
        T.True(data.GetValue(3, 8).IsEmpty && data.GetValue(6, 8).IsEmpty, "I4:I7 are empty again");
        Number(reply, DataSheet, 1, 10, 12, "K2 once the range is three rows again");

        // A number in place of the old array formula: the cells it filled are emptied.
        reply = Ask(session, """{"action":"edit","cells":[[1,8,0,1,5]]}""");
        T.True(data.GetValue(1, 8).IsEmpty && data.GetValue(2, 8).IsEmpty, "I2:I3 are emptied with the formula");
        Number(reply, DataSheet, 0, 10, 0, "K1 over the emptied cells");
        Number(reply, DataSheet, 1, 10, 5, "K2 over the number");

        // An old array formula whose range holds another formula is not its own to fill: it is not read.
        reply = Ask(session, """{"action":"edit","cells":[[1,8,0,0,null,null,"=A1:A5*2","f",1,3]]}""");
        T.Same(Cell(reply, DataSheet, 0, 8).GetProperty("e").GetString(), Unsupported, "I1:K1 holds K1's formula");
        T.Same(data.GetFormulaKind(0, 8), FormulaKind.NotRead, "such a formula is not read");
        T.Same(data.GetFormulaKind(0, 10), FormulaKind.Ordinary, "and K1 keeps its formula");
        // One the page says is not read.
        reply = Ask(session, """{"action":"edit","cells":[[1,8,0,0,null,null,"=A1+1","n"]]}""");
        T.Same(Cell(reply, DataSheet, 0, 8).GetProperty("e").GetString(), Unsupported, "a formula that is not read is not calculated");

        // A formula the file gave as an ordinary one, sent again as it stands: still ordinary.
        T.Same(data.GetFormulaKind(0, 2), FormulaKind.Ordinary, "C1 came from the file as an ordinary formula");
        reply = Ask(session, """{"action":"edit","cells":[[1,2,0,0,null,null,"SUM(A1:A5)","o"]]}""");
        T.Same(data.GetFormulaKind(0, 2), FormulaKind.Ordinary, "C1 sent again is an ordinary formula still");
        Number(reply, DataSheet, 0, 2, 15, "C1 sent again");
    }

    /// <summary>
    /// A column of results, or the cells an array formula fills, reaches the page as one list of values with its
    /// marks, and says the same as the cells would one by one.
    /// </summary>
    static void Blocks()
    {
        var session = Small();
        var data = session.Workbook.Sheets[DataSheet];

        // An array formula that fills twenty cells.
        var reply = Ask(session, """{"action":"edit","cells":[[1,8,0,0,null,null,"=SEQUENCE(20)*A5","d"]]}""");
        var listed = Listed(reply);
        T.True(listed.InBlocks >= 19, "the cells an array formula fills come in a block");
        Number(reply, DataSheet, 0, 8, 5, "I1");
        Number(reply, DataSheet, 1, 8, 10, "I2");
        Number(reply, DataSheet, 19, 8, 100, "I20, the last cell the array fills");
        T.True(Has(Cell(reply, DataSheet, 1, 8), "spill") && Has(Cell(reply, DataSheet, 19, 8), "spill"), "the filled cells are marked");
        T.True(!Has(Cell(reply, DataSheet, 0, 8), "spill"), "the formula's own cell is not");
        T.True(Cell(reply, DataSheet, 20, 8).ValueKind == JsonValueKind.Undefined, "nothing is listed beyond the array");
        var numbers = Block(reply, DataSheet, 5, 8);
        T.True(numbers.TryGetProperty("d", out _) && !numbers.TryGetProperty("x", out _) && !numbers.TryGetProperty("v", out _), "numbers alone go as their bytes");
        T.Same(numbers.GetProperty("r").GetInt32() + numbers.GetProperty("n").GetInt32(), 20, "the block ends with the array");

        // One formula filled down twelve rows, whose results are an error, a text, true, numbers and empty texts.
        var fill = new StringBuilder("""{"action":"edit","cells":[""");
        for (int i = 0; i < 12; i++)
        {
            int n = i + 1;
            fill.Append(i == 0 ? "" : ",").Append(CultureInfo.InvariantCulture,
                $"[1,10,{i},0,null,null,\"=IF(A{n}=\\\"\\\",\\\"\\\",IF(A{n}>3,A{n}*2,IF(A{n}=3,A{n}>2,IF(A{n}=2,\\\"two\\\",1/0))))\",\"o\"]");
        }
        reply = Ask(session, fill.Append("]}").ToString());
        T.True(reply.GetProperty("ok").GetBoolean(), "the filled column is taken");
        T.True(Listed(reply).InBlocks >= 12, "a column of results comes in a block");
        T.Same(Cell(reply, DataSheet, 0, 10).GetProperty("e").GetString(), "#DIV/0!", "K1, an error in a block");
        T.Same(Cell(reply, DataSheet, 1, 10).GetProperty("t").GetString(), "two", "K2, a text in a block");
        T.True(Cell(reply, DataSheet, 2, 10).GetProperty("b").GetBoolean(), "K3, true in a block");
        Number(reply, DataSheet, 3, 10, 8, "K4, a number in a block");
        Number(reply, DataSheet, 4, 10, 10, "K5");
        T.Same(Cell(reply, DataSheet, 5, 10).GetProperty("t").GetString(), "", "K6, an empty text in a block");
        T.Same(Cell(reply, DataSheet, 11, 10).GetProperty("t").GetString(), "", "K12, the last of the block");
        var texts = Block(reply, DataSheet, 0, 10);
        T.True(texts.TryGetProperty("v", out _) && !texts.TryGetProperty("d", out _), "a block with few numbers goes as a list of values");

        // Mostly numbers: they go as their bytes, and the cells that are not numbers are named beside them.
        fill = new StringBuilder("""{"action":"edit","cells":[""");
        for (int i = 0; i < 12; i++)
        {
            int n = i + 1;
            fill.Append(i == 0 ? "" : ",").Append(CultureInfo.InvariantCulture,
                $"[1,12,{i},0,null,null,\"=IF(A{n}=2,\\\"two\\\",IF(A{n}=4,1/0,IF(A{n}=5,A{n}>4,A{n}*2.5)))\",\"o\"]");
        }
        reply = Ask(session, fill.Append("]}").ToString());
        var mixed = Block(reply, DataSheet, 0, 12);
        bool hasBytes = mixed.TryGetProperty("d", out var bytes), hasOthers = mixed.TryGetProperty("x", out var others);
        T.True(hasBytes && hasOthers && !mixed.TryGetProperty("v", out _), "numbers as bytes, the rest beside them");
        T.Same(mixed.GetProperty("n").GetInt32(), 12, "twelve cells in the block");
        T.Same(others.GetRawText(), """[1,"two",3,{"e":"#DIV/0!"},4,true]""", "the cells that are not numbers, each with its place");
        var raw = bytes.GetBytesFromBase64();
        T.Same(raw.Length, 96, "eight bytes for each of the twelve");
        T.Same(BinaryPrimitives.ReadDoubleLittleEndian(raw), 2.5, "M1 among the bytes");
        T.Same(BinaryPrimitives.ReadDoubleLittleEndian(raw.AsSpan(8)), 0.0, "nothing of a cell that is not a number is among the bytes");
        Number(reply, DataSheet, 0, 12, 2.5, "M1");
        T.Same(Cell(reply, DataSheet, 1, 12).GetProperty("t").GetString(), "two", "M2, a text beside the numbers");
        Number(reply, DataSheet, 2, 12, 7.5, "M3");
        T.Same(Cell(reply, DataSheet, 3, 12).GetProperty("e").GetString(), "#DIV/0!", "M4, an error beside the numbers");
        T.True(Cell(reply, DataSheet, 4, 12).GetProperty("b").GetBoolean(), "M5, true beside the numbers");
        Number(reply, DataSheet, 5, 12, 0, "M6");
        Number(reply, DataSheet, 11, 12, 0, "M12, the last of the block");

        // Nothing is rounded on the way: numbers that need every digit, the largest and smallest, and minus zero.
        string[] exact = ["1/3", "0.1+0.2", "-1/3", "PI()", "1/7", "123456789012345678", "1.7976931348623157E+308", "2.2250738585072014E-308", "-0", "1E+15", "-999999999999999", "0.1"];
        fill = new StringBuilder("""{"action":"edit","cells":[""");
        for (int i = 0; i < exact.Length; i++) fill.Append(i == 0 ? "" : ",").Append(CultureInfo.InvariantCulture, $"[1,14,{i},0,null,null,\"={exact[i]}\",\"o\"]");
        reply = Ask(session, fill.Append("]}").ToString());
        raw = Block(reply, DataSheet, 0, 14).GetProperty("d").GetBytesFromBase64();
        T.Same(raw.Length, exact.Length * sizeof(double), "eight bytes for each");
        for (int i = 0; i < exact.Length; i++)
        {
            double kept = data.GetNumber(i, 14);
            T.True(!double.IsNaN(kept), "=" + exact[i] + " is a number");
            T.Same(BitConverter.DoubleToInt64Bits(BinaryPrimitives.ReadDoubleLittleEndian(raw.AsSpan(i * sizeof(double)))), BitConverter.DoubleToInt64Bits(kept), "every bit of =" + exact[i]);
        }
        T.Same(data.GetNumber(1, 14), 0.30000000000000004, "0.1+0.2 as a computer adds them");
        T.True(double.IsNegative(data.GetNumber(8, 14)) == double.IsNegative(BinaryPrimitives.ReadDoubleLittleEndian(raw.AsSpan(8 * sizeof(double)))), "the sign of a zero is kept");

        // Everything at once: the same two lists, and every result in one of them, once.
        var all = Ask(session, """{"action":"all"}""");
        listed = Listed(all);
        T.Same(all.GetProperty("count").GetInt32(), listed.All, "the count is of the results in both lists");
        T.Same(listed.All, 6 + 20 + 12 + 12 + 12, "the six formulas of the file, the array and the three filled columns");
        T.True(listed.InBlocks >= 56, "the array and the filled columns are in blocks");
        for (int row = 0; row < 20; row++)
        {
            var cell = Cell(all, DataSheet, row, 8);
            T.Same(cell.GetProperty("n").GetDouble(), data.GetNumber(row, 8), "column I among all, row " + (row + 1));
            T.Same(Has(cell, "spill"), data.GetState(row, 8).Spilled, "its mark, row " + (row + 1));
        }

        // Marks in a block: a column from a file with two wrong results (on hold) and one the engine does not calculate
        // (for viewing only), among results that are confirmed.
        var builder = new FormulaSession.Builder();
        var sheet = builder.AddSheet("S");
        for (int i = 0; i < 12; i++) builder.AddCell(sheet, i, 0, 1, i + 1, null, null);
        for (int i = 0; i < 12; i++)
        {
            string formula = i == 7 ? "WEBSERVICE(A1)" : $"A{i + 1}*2";
            builder.AddCell(sheet, i, 1, 1, i is 3 or 4 ? 99 : i == 7 ? 0.25 : 2 * (i + 1), null, formula);
        }
        var marked = builder.Finish();
        var column = marked.Workbook.Sheets[0];
        all = Ask(marked, """{"action":"all"}""");
        T.Same(Listed(all), (12, 12), "twelve results, all in one block");
        int held = 0, preview = 0;
        for (int row = 0; row < 12; row++)
        {
            var cell = Cell(all, 0, row, 1);
            var state = column.GetState(row, 1);
            T.Same(cell.GetProperty("n").GetDouble(), column.GetNumber(row, 1), "the value in the block, row " + (row + 1));
            T.Same(Has(cell, "held"), state.Held, "on hold or not, row " + (row + 1));
            T.Same(Has(cell, "preview"), state.Preview, "for viewing only or not, row " + (row + 1));
            T.True(!Has(cell, "spill"), "no cell of the column was filled by an array");
            if (state.Held) held++;
            if (state.Preview) preview++;
        }
        T.Same(held, 2, "the two wrong results are on hold");
        T.True(preview >= 1, "the result the engine does not calculate is for viewing only");
        T.True(Has(Cell(all, 0, 7, 1), "preview") && !Has(Cell(all, 0, 6, 1), "preview") && !Has(Cell(all, 0, 8, 1), "preview"), "the mark is on that cell and not its neighbours");
    }

    static void BadRequests()
    {
        var session = Small();
        var data = session.Workbook.Sheets[DataSheet];
        string[] bad =
        [
            "", "not json", "[]", "{}", """{"action":"nothing"}""",
            """{"action":"edit","cells":7}""",
            """{"action":"edit","cells":[[1,0,0]]}""",
            """{"action":"edit","cells":[[1,0,0,1,"ten"]]}""",
            """{"action":"edit","cells":[[1,0,0,1,10,5]]}""",
            """{"action":"edit","cells":[[1,0,0,1,10,null,7]]}""",
            """{"action":"edit","cells":[[1,0,0,1,10,null,null,null]]}""",
            """{"action":"edit","cells":[[1.5,0,0,1,10]]}""",
            // A formula that does not say how it is read, or says it badly.
            """{"action":"edit","cells":[[1,0,0,0,null,null,"=A2+1"]]}""",
            """{"action":"edit","cells":[[1,0,0,0,null,null,"=A2+1",null]]}""",
            """{"action":"edit","cells":[[1,0,0,0,null,null,"=A2+1",1]]}""",
            """{"action":"edit","cells":[[1,0,0,0,null,null,"=A2+1","x"]]}""",
            """{"action":"edit","cells":[[1,0,0,0,null,null,"=A2+1","o",1]]}""",
            """{"action":"edit","cells":[[1,0,0,0,null,null,"=A2:A3","f"]]}""",
            """{"action":"edit","cells":[[1,0,0,0,null,null,"=A2:A3","f",2]]}""",
            """{"action":"edit","cells":[[1,0,0,0,null,null,"=A2:A3","f",0,1]]}""",
            """{"action":"edit","cells":[[1,0,0,0,null,null,"=A2:A3","f",2,1.5]]}""",
            """{"action":"edit","cells":[[1,0,0,0,null,null,"=A2:A3","f",2,1,1]]}""",
            // The first cell is good and the second is not: neither is applied.
            """{"action":"edit","cells":[[1,0,0,1,99],[9,0,0,1,10]]}""",
            """{"action":"edit","cells":[[1,0,0,1,99],[1,0,-1,1,10]]}""",
            """{"action":"edit","cells":[[1,0,0,1,99],[1,16384,0,1,10]]}""",
            """{"action":"edit","cells":[[1,0,0,1,99],[1,0,1048576,1,10]]}""",
            """{"action":"edit","cells":[[1,0,0,1,99],[1,0,0,7,10]]}""",
            """{"action":"window","sheet":5,"row":0,"col":0,"rows":2,"cols":2}""",
            """{"action":"window","sheet":0,"row":0,"col":0,"rows":100001,"cols":2}""",
        ];
        foreach (string request in bad)
        {
            var reply = Ask(session, request);
            T.True(reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("error", out var error) && error.GetString()!.Length > 0,
                "an error is the whole reply to: " + request);
            T.Same(data.GetNumber(0, 0), 1.0, "nothing was applied by: " + request);
            T.Same(data.GetNumber(0, 2), 15.0, "nothing was calculated by: " + request);
        }
        // And the session still works.
        var good = Ask(session, """{"action":"edit","cells":[[1,0,0,1,2]]}""");
        Number(good, DataSheet, 0, 2, 16, "an edit after the refused ones");
    }

    /// <summary>
    /// The question whether the file or this engine is right about a formula is the user's to settle. Overwriting the
    /// formula puts it aside, and an Undo that brings the formula back brings the question back with it.
    /// </summary>
    static void HoldsComeBack()
    {
        string Holds(FormulaSession session, string which) => Ask(session, """{"action":"holds"}""").GetProperty(which).GetRawText();
        string there = $"[[{DataSheet},2,1]]";
        void Edit(FormulaSession session, string content) => T.True(Ask(session, $$"""{"action":"edit","cells":[[1,2,1,{{content}}]]}""").GetProperty("ok").GetBoolean(), content);
        const string another = """0,null,null,"=A1*3","o" """, value = "1,7", nothing = "0";
        foreach (string over in new[] { another, value, nothing })
        {
            var session = Small();
            var data = session.Workbook.Sheets[DataSheet];
            string back = $"0,null,null,\"{data.GetFormula(1, 2)}\",\"o\"";
            T.Same(Holds(session, "held"), there, "C2 is on hold at opening");
            Edit(session, over);
            T.Same(Holds(session, "held"), "[]", "overwritten: nothing is in question, " + over);
            Edit(session, back);
            T.Same(Holds(session, "held"), there, "the formula that was on hold is there again, and on hold again, after " + over);
            T.True(data.GetState(1, 2).Held && !data.GetState(1, 2).Usable, "and not for use");
            T.Same(data.GetNumber(1, 2), 2.0, "with the result worked out here");
            Edit(session, "0,null,null,\"=A1*4\",\"o\"");
            Edit(session, over);
            Edit(session, back);
            T.Same(Holds(session, "held"), there, "after two other contents too");
            // Rows put in and taken back in between change nothing of it.
            Edit(session, over);
            Ask(session, $$"""{"action":"lines","sheet":{{DataSheet}},"of":"rows","put":true,"at":0,"count":2,"how":"new"}""");
            Ask(session, $$"""{"action":"lines","sheet":{{DataSheet}},"of":"rows","put":true,"at":0,"count":2,"how":"undo"}""");
            Edit(session, back);
            T.Same(Holds(session, "held"), there, "after rows were put in and taken back");
            // Released while the formula was away: the choice was for every result in question at opening, this one too.
            Edit(session, over);
            Ask(session, """{"action":"release"}""");
            Edit(session, back);
            T.Same(Holds(session, "held"), "[]", "released while it was away");
            T.Same(Holds(session, "released"), there, "and a save carries the question still");
            T.True(data.GetState(1, 2).Usable, "for use in this session");
            Edit(session, over);
            T.Same(Holds(session, "released"), "[]", "overwritten, it has nothing to carry");
            Edit(session, back);
            T.Same(Holds(session, "released"), there, "and has again when it is back");
            // The same formula in another cell was never in question.
            Ask(session, $$"""{"action":"edit","cells":[[1,6,1,{{back}}]]}""");
            T.True(data.GetState(1, 6).Usable, "the same formula elsewhere");
        }
    }

    /// <summary>
    /// What a formula's text does not say comes back with it when what took its place is taken back: what it remembers
    /// of deleted rows and columns, and whether its result is in question (the review of 1.4.0, findings 2 and 11).
    /// </summary>
    static void FormulasComeBack()
    {
        string Lines(string of, int at, string how) => $$"""{"action":"lines","sheet":1,"of":"{{of}}","put":false,"at":{{at}},"count":1,"how":"{{how}}"}""";
        void Done(FormulaSession session, string request) { var reply = Ask(session, request); T.True(Has(reply, "ok"), request + ": " + reply.GetRawText()); }
        void Put(FormulaSession session, int sheet, int row, int col, string content) => Done(session, $$"""{"action":"edit","cells":[[{{sheet}},{{col}},{{row}},{{content}}]]}""");
        string Formula(string text) => $"0,null,null,{JsonSerializer.Serialize("=" + text)},\"o\"";

        // Values, deleted lines and edits over the formulas, taken back in the opposite order, twice.
        (int Sheet, int Row, int Col, string Text)[] formulas =
        [
            (1, 0, 3, "SUM(A2:A4)"), (1, 0, 4, "D1+1"), (1, 0, 5, "A2*10"), (1, 0, 6, "SUM('data'!$b$3:a2)&\"a2\""), (1, 3, 3, "SUM(A1:A4,B2)"),
            (0, 0, 0, "SUM(Data!A2:A3)"), (0, 1, 0, "Data!B2"),
        ];
        foreach (var (of, at) in new[] { ("rows", 1), ("columns", 0) })
        {
            var builder = new FormulaSession.Builder();
            var sheets = new[] { builder.AddSheet("Summary"), builder.AddSheet("Data") };
            for (int i = 0; i < 4; i++) { builder.AddCell(sheets[1], i, 0, 1, i + 1, null, null); builder.AddCell(sheets[1], i, 1, 1, 10 * i, null, null); }
            foreach (var f in formulas) builder.AddCell(sheets[f.Sheet], f.Row, f.Col, 0, double.NaN, null, f.Text);
            var session = builder.Finish();
            string Now() => string.Join("; ", session.Workbook.Sheets.SelectMany(s => Enumerable.Range(0, 4).SelectMany(r => Enumerable.Range(0, 8).Select(c => $"{Read(s.GetFormulaKept(r, c))} {s.GetValue(r, c)}"))));
            static string? Read(string? kept) => kept == null || Memo.In(kept) ? kept : ReplacedFormulas.Reading(kept);
            string before = Now();
            T.Same(session.Workbook.Sheets[1].GetNumber(0, 3), 9.0, "SUM(A2:A4)");
            int differ = 0;
            foreach (string how in new[] { "new", "redo" })
            {
                Done(session, Lines(of, at, how));
                foreach (var f in formulas)
                {
                    int row = f.Sheet == 1 && of == "rows" && f.Row > at ? f.Row - 1 : f.Row, col = f.Sheet == 1 && of == "columns" ? f.Col - 1 : f.Col;
                    string text = session.Workbook.Sheets[f.Sheet].GetFormula(row, col)!;
                    if (text != f.Text) differ++;
                    Put(session, f.Sheet, row, col, "1,77");
                    Put(session, f.Sheet, row, col, Formula("1+1"));
                    Put(session, f.Sheet, row, col, "1,77");
                    // The page may spell it as the file did: capitals, quotation marks and corners are no difference.
                    Put(session, f.Sheet, row, col, Formula(how == "new" ? text : text.Replace("SUM", "sum").Replace("Data!", "'data'!")));
                }
                Done(session, Lines(of, at, "undo"));
                T.Same(Now(), before, $"{of} taken out, edits over the formulas, all taken back, {how}");
            }
            T.True(differ >= 10, $"{differ} formulas read differently after the deletion");
        }

        // The name in a formula has gone to another worksheet, or the worksheet to a name that looks the same: it is another formula, which
        // reads what its text says and was never in question.
        foreach (var (sheets, change, typed, expected, back) in new (string[], string?, string, double, bool)[]
        {
            (["Home", "Study"], "[[0,\"Home\"],[1,\"ſtudy\"]]", "IFERROR('ſtudy'!A1,0)", 44, false), (["Home", "Study"], "[[0,\"Home\"],[1,\"Revised\"]]", "IFERROR(Revised!A1,0)", 44, false),
            (["Home", "S", "ſ"], null, "IFERROR(ſ!A1,0)", 7, false), (["Home", "S", "ſ"], null, "IFERROR('s'!A1,0)", 44, true),
            (["Home", "Study", "Other"], "[[0,\"Home\"],[1,\"Older\"],[2,\"Study\"]]", "IFERROR(Study!A1,0)", 7, false), (["Home", "Study"], "[[0,\"Home\"],[1,\"STUDY\"]]", "IFERROR(study!A1,0)", 44, true),
        })
            foreach (bool released in new[] { true, false })
            {
                var builder = new FormulaSession.Builder();
                var made = sheets.Select(builder.AddSheet).ToArray();
                builder.AddCell(made[1], 0, 0, 1, 44, null, null);
                if (made.Length > 2) builder.AddCell(made[2], 0, 0, 1, 7, null, null);
                builder.AddCell(made[0], 0, 1, 1, 999, null, $"IFERROR({sheets[1]}!A1,0)");
                builder.AddCell(made[0], 0, 2, 1, 1998, null, "B1*2");
                var session = builder.Finish();
                string Marked() => Ask(session, """{"action":"holds"}""") is var holds ? holds.GetProperty("held").GetArrayLength() + " held, " + holds.GetProperty("released").GetArrayLength() + " released" : "";
                T.Same(Marked(), "1 held, 0 released", "B1 is on hold at opening");
                if (released) Done(session, """{"action":"release"}""");
                Put(session, 0, 0, 1, "1,3");
                if (change != null) Done(session, $$"""{"action":"sheets","list":{{change}}}""");
                Put(session, 0, 0, 1, Formula(typed));
                string what = $"{typed} after {change ?? "nothing"}{(released ? ", released before" : "")}";
                var home = session.Workbook.Sheets[0];
                T.Same(home.GetNumber(0, 1), expected, what);
                T.Same(home.GetNumber(0, 2), 2 * expected, what + ": what reads it");
                T.Same(Marked(), !released ? $"{(back ? 1 : 0)} held, 0 released" : $"0 held, {(back ? 1 : 0)} released", what);
                Put(session, 1, 0, 0, "1,90");
                T.Same(home.GetNumber(0, 1), expected == 44 ? 90.0 : expected, what + ": and follows its worksheet");
            }

        // Two results on hold that stand in one cell, one after the other: each has its own question.
        {
            var builder = new FormulaSession.Builder();
            builder.AddSheet("First");
            var data = builder.AddSheet("Data");
            builder.AddCell(data, 0, 0, 1, 2, null, null);
            builder.AddCell(data, 1, 0, 1, 3, null, null);
            builder.AddCell(data, 0, 1, 1, 901, null, "A1*3");
            builder.AddCell(data, 1, 1, 1, 902, null, "A2*5");
            var session = builder.Finish();
            string Held() => Ask(session, """{"action":"holds"}""").GetProperty("held").GetRawText();
            T.Same(Held(), "[[1,1,0],[1,1,1]]", "both are on hold at opening");
            Put(session, 1, 0, 1, "1,65");
            Done(session, Lines("rows", 0, "new"));
            Put(session, 1, 0, 1, "1,66");
            T.Same(Held(), "[]", "both are away");
            Put(session, 1, 0, 1, Formula("A1*5"));
            T.Same(Held(), "[[1,1,0]]", "the second is back");
            Done(session, Lines("rows", 0, "undo"));
            Put(session, 1, 0, 1, Formula("A1*3"));
            T.Same(Held(), "[[1,1,1],[1,1,0]]", "and the first");
            Put(session, 1, 0, 1, "1,65");
            Put(session, 1, 0, 1, Formula("A1*4"));
            T.Same(Held(), "[[1,1,1]]", "another formula in its place was never in question");
            Put(session, 1, 0, 1, Formula("A1*3"));
            T.Same(Held(), "[[1,1,1],[1,1,0]]", "after another formula");
        }

        // Released while the formula was out with its row or column, or replaced before that: released when it is back, and worked out here.
        foreach (string of in new[] { "rows", "columns" })
        {
            var session = Small();
            var data = session.Workbook.Sheets[DataSheet];
            string Held(string which) => Ask(session, """{"action":"holds"}""").GetProperty(which).GetRawText();
            T.Same(Held("held"), $"[[{DataSheet},2,1]]", "C2 is on hold at opening");
            string back = data.GetFormula(1, 2)!;
            Done(session, Lines(of, of == "rows" ? 1 : 2, "new"));
            T.Same(Held("held"), "[]", $"{of} taken out: nothing is in question");
            Done(session, """{"action":"release"}""");
            Done(session, Lines(of, of == "rows" ? 1 : 2, "undo"));
            T.Same(data.GetFormula(1, 2), back, "the formula is back");
            T.Same(Held("held") + Held("released"), $"[][[{DataSheet},2,1]]", $"released while it was out with its {of}");
            T.True(data.GetState(1, 2).Usable && data.GetNumber(1, 2) == 2.0, "for use, as worked out here");
        }

        foreach (var (one, other, same) in new[]
        {
            ("SUM(Data!B5:$A$1)", "sum('DATA'!$A$1:B5)", true), ("_xlfn._xlws.SORT(A1:A3)", "SORT(A1:A3)", true), ("A1 & \"a1\"", "a1 & \"a1\"", true), ("LET(_xlpm.x,1,x)", "let(X,1,X)", true),
            ("A1&\"a1\"", "A1&\"A1\"", false), ("_xlfn.Data!A1", "Data!A1", false), ("'_xlfn.Data'!A1", "Data!A1", false), ("'-Data'!A1", "-Data!A1", false), ("'1+Data'!A1", "1+Data!A1", false), ("SUM('Data'!Total,'It''s'!A1)", "sum(DATA!total,'it''S'!a1)", true), ("'It''s'!A1", "'Its'!A1", false), ("TRUE!A1", "'true'!A1", true), ("'-Data'!Total", "-Data!Total", false), ("SUM(A1:A3 A2:B2)", "SUM(A1:A3,A2:B2)", false), ("$A1", "A1", false), ("5:3", "3:5", true), ("C:$A", "$A:C", true),
        })
            T.Same(ReplacedFormulas.Reading(one) == ReplacedFormulas.Reading(other), same, $"{one} and {other}: {ReplacedFormulas.Reading(one)}, {ReplacedFormulas.Reading(other)}");
    }

    static void ReadingBack()
    {
        var session = Small();
        var all = Ask(session, """{"action":"all"}""");
        T.Same(all.GetProperty("count").GetInt32(), 6, "every formula cell is listed");
        Number(all, DataSheet, 0, 2, 15, "C1 among all");
        T.True(Has(Cell(all, DataSheet, 1, 2), "held"), "C2 is listed as on hold");
        T.True(Has(Cell(all, DataSheet, 1, 2), "saved"), "what a result on hold shows is the file's");
        var opening = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(opening)) session.WriteOpening(w);
        string opened = Encoding.UTF8.GetString(opening.WrittenSpan);
        T.True(opened.Contains($"\"differ\":[[{DataSheet},2,1,3,2]]"), "opening lists the difference with the file's value and the value worked out here: " + opened);
        var holds = Ask(session, """{"action":"holds"}""");
        T.Same(holds.GetProperty("held").GetRawText(), $"[[{DataSheet},2,1]]", "the formula on hold");
        T.Same(holds.GetProperty("released").GetRawText(), "[]", "none released yet");

        var counts = Ask(session, """{"action":"counts"}""");
        T.Same(counts.GetProperty("changes").GetInt64(), 0L, "nothing has changed the workbook yet");
        T.Same(counts.GetProperty("confirmed").GetInt64(), 5L, "confirmed");
        T.Same(counts.GetProperty("held").GetInt64(), 1L, "on hold");

        var window = Ask(session, """{"action":"window","sheet":1,"row":0,"col":0,"rows":2,"cols":3}""");
        T.Same(window.GetProperty("values")[0][0].GetDouble(), 1.0, "the window's first cell");
        T.Same(window.GetProperty("values")[1][2].GetDouble(), 3.0, "the window shows the held value");
        T.Same(window.GetProperty("marks")[0][2].GetInt32(), 2, "and marks it as on hold");

        // Releasing the holds works the result out here; it is then the engine's own.
        var released = Ask(session, """{"action":"release"}""");
        Number(released, DataSheet, 1, 2, 2, "C2 once released");
        T.True(!Has(Cell(released, DataSheet, 1, 2), "held"), "C2 is no longer on hold");
        var after = Ask(session, """{"action":"counts"}""");
        T.Same(after.GetProperty("held").GetInt64(), 0L, "nothing is on hold");
        T.Same(after.GetProperty("changes").GetInt64() > 0, true, "the session says that it has been changed");
        // The user's choice is for the session: a save still carries the hold, wherever the formula has moved to.
        holds = Ask(session, """{"action":"holds"}""");
        T.True(holds.GetProperty("held").GetRawText() == "[]" && holds.GetProperty("released").GetRawText() == $"[[{DataSheet},2,1]]", "a released hold is remembered: " + holds.GetRawText());
        Ask(session, $$"""{"action":"lines","sheet":{{DataSheet}},"of":"rows","put":true,"at":0,"count":1,"how":"new"}""");
        T.Same(Ask(session, """{"action":"holds"}""").GetProperty("released").GetRawText(), $"[[{DataSheet},2,2]]", "and moves with its formula");
        Ask(session, $$"""{"action":"lines","sheet":{{DataSheet}},"of":"rows","put":true,"at":0,"count":1,"how":"undo"}""");
        T.Same(Ask(session, """{"action":"holds"}""").GetProperty("released").GetRawText(), $"[[{DataSheet},2,1]]", "and back");

        // An array formula fills cells; they are listed with the formula's own cell.
        Ask(session, """{"action":"edit","cells":[[1,8,0,0,null,null,"=SEQUENCE(3)*A5","d"]]}""");
        all = Ask(session, """{"action":"all"}""");
        Number(all, DataSheet, 2, 8, 15, "the last cell the array fills");
        T.True(Has(Cell(all, DataSheet, 2, 8), "spill") && !Has(Cell(all, DataSheet, 0, 8), "spill"), "filled cells are marked, the formula's own cell is not");
        T.Same(all.GetProperty("count").GetInt32(), 9, "six formulas, one more, and the two cells it fills");
        T.Same(all.GetProperty("arrays").GetRawText(), $"[[{DataSheet},8,0,1,3]]", "and the range it fills is named: sheet, column, row, columns, rows");

        // A formula entered anew is no longer the one that was in question.
        Ask(session, $$"""{"action":"edit","cells":[[{{DataSheet}},2,1,0,null,null,"=A2*2","o"]]}""");
        T.Same(Ask(session, """{"action":"holds"}""").GetProperty("released").GetRawText(), "[]", "a formula entered anew is not carried as a hold");
    }

    /// <summary>
    /// The page reads the cells for its analyses, and must not take for missing values those that an array formula may yet
    /// fill: every answer names them ("rooms": sheet, column, row, columns, rows, column of the formula, size known).
    /// </summary>
    static void RoomsForThePage()
    {
        static string Rooms(JsonElement reply) => reply.TryGetProperty("rooms", out var rooms) ? rooms.GetRawText() : "none";
        const int rows = Sheet.MaxRows, cols = Sheet.MaxColumns;
        var builder = new FormulaSession.Builder();
        var data = builder.AddSheet("Data");
        var more = builder.AddSheet("More");
        builder.AddCell(data, 0, 0, 1, 1, null, null);
        for (int r = 5; r < 8; r++) builder.AddCell(data, r, 1, 1, r, null, null);
        builder.AddCell(more, 0, 0, 1, 1, null, null);
        var session = builder.Finish();
        JsonElement Put(int sheet, int row, int col, string content) => Ask(session, $$"""{"action":"edit","cells":[[{{sheet}},{{col}},{{row}},{{content}}]]}""");
        void All(string expected, string what) => T.Same(Rooms(Ask(session, """{"action":"all"}""")), expected, what + ", all");

        // An array without room wants a range of a certain size, whatever stands in it.
        T.Same(Rooms(Put(0, 0, 1, "0,null,null,\"=SEQUENCE(A1)\",\"d\"")), "none", "an array of one cell");
        T.Same(Rooms(Put(0, 0, 0, "1,5")), "none", "an array that has room");
        T.Same(Rooms(Put(0, 0, 0, "1,7")), "[[0,1,0,1,7,1,1]]", "an array of seven in the way of which three numbers stand");
        All("[[0,1,0,1,7,1,1]]", "an array without room");
        T.Same(Rooms(Put(0, 0, 0, "1,2")), "none", "an array that has room again");

        // One for viewing only could be of any size: along its row and down to the next cell in use, never further than in the column before.
        Put(0, 3, 3, "1,4");
        Put(1, 0, 0, "1,0");
        const string viewing = "0,null,null,\"=SEQUENCE(1)+GETPIVOTDATA(\\\"x\\\",A1)\",\"d\"";
        T.Same(Rooms(Put(0, 1, 2, viewing)), $"[[0,2,1,1,{rows - 1},2,0],[0,3,1,{cols - 3},2,2,0]]", "an array that is not calculated");
        T.Same(Rooms(Put(0, 1, 3, "1,3")), $"[[0,2,1,1,{rows - 1},2,0]]", "with a value beside it");
        T.Same(Rooms(Put(0, 2, 2, "1,3")), "none", "and one below it");
        Put(0, 2, 2, "0");

        // Many of them, one below another, are one range, and a worksheet taken out has none.
        var cells = Enumerable.Range(3, 40).Select(r => $"[0,2,{r},{viewing}]");
        T.Same(Rooms(Ask(session, "{\"action\":\"edit\",\"cells\":[" + string.Join(",", cells) + "]}")),
            $"[[0,2,1,1,{rows - 1},2,0],[0,2,4,{cols - 2},{rows - 4},2,0]]".Replace($"[0,2,1,1,{rows - 1},2,0]", "[0,2,1,1,2,2,0]"), "forty below it");
        T.Same(Rooms(Ask(session, """{"action":"lines","sheet":0,"of":"rows","put":true,"at":0,"count":3,"how":"new"}""")),
            $"[[0,2,4,1,2,2,0],[0,2,7,{cols - 2},{rows - 7},2,0]]", "three rows further down");
        T.Same(Rooms(Ask(session, """{"action":"sheets","list":[[1,"More"]]}""")), "none", "their worksheet taken out");
        T.Same(Rooms(Ask(session, """{"action":"sheets","list":[[1,"More"],[0,"Data"]]}""")).Contains("[1,2,4,1,2,2,0]"), true, "and put back behind the other");

        // Up to 2,000 of a kind on a worksheet are named one by one. More are told by their columns: each column ends where its last
        // range does, a column beside them has none, and the other kind is named as before (second review of 1.4.0, finding 7).
        foreach (int count in new[] { 1999, 2000, 2001, 5000 })
        {
            builder = new FormulaSession.Builder();
            builder.AddSheet("Data");
            session = builder.Finish();
            string Blocked(int column, int row) => $"[0,{column},{row},0,null,null,\"=SEQUENCE(2,2)\",\"d\"],[0,{column},{row + 1},1,1]";
            var pairs = Enumerable.Range(0, count - 2).Select(k => Blocked(0, 3 + 2 * k)).Append(Blocked(5, 6)).Append(Blocked(6, 30)).Append($"[0,9,1,{viewing}],[0,10,1,1,4],[0,9,40,1,4]");
            string all = Rooms(Ask(session, "{\"action\":\"edit\",\"cells\":[" + string.Join(",", pairs) + "]}"));
            const string beside = "[0,9,1,1,39,9,0]]";
            string first = "[[0,0,3,2,2,0,1],[0,0,5,2,2,0,1],", last = $"[0,0,{2 * count - 3},2,2,0,1],[0,5,6,2,2,5,1],[0,6,30,2,2,6,1],{beside}";
            if (count > 2000) T.Same(all, $"[[0,0,3,2,{2 * count - 4},-1,1],[0,5,6,1,2,-1,1],[0,6,6,1,26,-1,1],[0,7,30,1,2,-1,1],{beside}", $"{count:N0} arrays without room, by columns");
            else T.True(all.StartsWith(first, StringComparison.Ordinal) && all.EndsWith(last, StringComparison.Ordinal) && all.Count(c => c == '[') == count + 2, $"{count:N0} arrays without room, one by one: {all[..60]} … {all[^90..]}");
        }
    }

    static void PartialResults()
    {
        // Agreement can confirm an unchecked function only against a complete saved result.
        foreach (bool complete in new[] { false, true })
        {
            var b = new Book();
            b.W.AgreementCountsAsChecked = true;
            b.W.BeginLoad();
            if (complete) b.Set("A2", 8);
            b.S.LoadFormula(0, 0, """=SEQUENCE(2,1,LEN(TEXT(1234.5,"0.00")))""", Value.Num(7), true, rows: 2);
            b.W.EndLoad();
            T.Same(b.W.VerifySaved().Count, 0, "a missing child did not disagree");
            T.Same(b.Usable("A1"), complete, "agreement requires a complete saved array");
            T.Same(b.Usable("A2"), complete, "a missing child cannot confirm itself");
        }
        // The sum is 1 with the stored inputs and 0 when the middle term rounds away.
        // Whether A1 came with its 2 must not change the review of B1 or its readers.
        foreach (string input in new[] { "1+1", "SHEETS()", "OFFSET(D1,0,0)+2" })
        foreach (bool saveInput in new[] { false, true })
        foreach (double? saved in new double?[] { null, 0, 1 })
        foreach (bool readersFirst in new[] { false, true })
        {
            bool conflict = saved == 0;
            var builder = new FormulaSession.Builder();
            var data = builder.AddSheet("Data");
            var other = builder.AddSheet("Other");
            void Put(Sheet sheet, int col, string formula, double? n) =>
                builder.AddCell(sheet, 0, col, n == null ? 0 : 1, n ?? 0, null, formula);
            void Input() => Put(data, 0, input, saveInput ? 2 : null);
            if (!readersFirst) Input();
            Put(other, 0, "IFERROR(Data!C1,19)", saved);
            Put(data, 2, "IFERROR(B1,17)", saved);
            Put(data, 1, "SUM(1E16,A1/2,-1E16)", saved);
            if (readersFirst) Input();
            Check(builder.Finish(), conflict);

            string Cell(int col, string formula, double? value) =>
                $$$"""{"col":{{{col}}},"row":0,"kind":"{{{(value == null ? "blank" : "number")}}}","text":"{{{value}}}","formula":"{{{formula}}}"}""";
            string cells = string.Join(",", Cell(0, input, saveInput ? 2 : null),
                Cell(1, "SUM(1E16,A1/2,-1E16)", saved), Cell(2, "IFERROR(B1,17)", saved));
            string reply = $$$"""
                {"sheets":[{"name":"Data","rows":1,"columns":3,"cells":[{{{cells}}}]},
                {"name":"Other","rows":1,"columns":1,"cells":[{{{Cell(0, "IFERROR(Data!C1,19)", saved)}}}]}]}
                """;
            Check(FormulaSession.FromReaderReply(Encoding.UTF8.GetBytes(reply), out _)!, conflict);
        }

        static void Check(FormulaSession session, bool conflict)
        {
            var data = session.Workbook.Sheets[0];
            var other = session.Workbook.Sheets[1];
            T.Same(session.Differences, conflict ? 1 : 0, "only a conflicting saved sum asks for review");
            T.True(data.IsUsable(0, 0) && data.GetNumber(0, 0) == 2, "the input formula works independently");
            foreach (var (sheet, col) in new[] { (data, 1), (data, 2), (other, 0) })
            {
                T.Same(sheet.GetNumber(0, col), conflict ? 0.0 : 1.0, "the saved result stays until review");
                T.Same(sheet.IsUsable(0, col), !conflict, "the sum and its readers wait together");
            }
            if (!conflict) return;
            Ask(session, """{"action":"release"}""");
            foreach (var (sheet, col) in new[] { (data, 1), (data, 2), (other, 0) })
                T.True(sheet.IsUsable(0, col) && sheet.GetNumber(0, col) == 1, "the accepted sum reaches both readers");
        }
    }

    static void FromJson()
    {
        const string reply = """
            {"id":"x","name":"t.xlsx","sheets":[{"name":"S","rows":3,"columns":3,"hidden":false,"cells":[
              {"col":0,"row":0,"text":"2026-01-05","kind":"datetime","formula":""},
              {"col":0,"row":1,"text":"06:00:00","kind":"timespan","formula":""},
              {"col":1,"row":0,"text":"46027.25","kind":"number","formula":"A1+A2"},
              {"col":1,"row":1,"text":"","kind":"blank","formula":"A2*24"}
            ]}],"calculation":{"mode":"auto","names":[]}}
            """;
        var session = FormulaSession.FromReaderReply(Encoding.UTF8.GetBytes(reply), out string? reason);
        T.True(session != null && reason == null, "a session from the reader's JSON");
        var sheet = session!.Workbook.Sheets[0];
        T.Same(sheet.GetNumber(1, 0), 0.25, "a time of day is a part of a day");
        T.Same(sheet.GetNumber(0, 1), 46027.25, "B1");
        T.True(sheet.GetState(0, 1).Usable, "B1 agrees with the file");
        T.Same(sheet.GetNumber(1, 1), 6.0, "B2 came without a result");
        T.Same(session.Differences, 0, "no differences");

        string from1904 = reply.Replace("\"hidden\":false,", "\"hidden\":false,\"date1904\":true,");
        T.True(FormulaSession.FromReaderReply(Encoding.UTF8.GetBytes(from1904), out reason) == null && reason == FormulaSession.Date1904Reason,
            "a workbook that counts from 1904 gets no session, and the reason is given");
    }

    // ---- hidden rows and filters ----

    /// <summary>Six numbers, 1 to 6, and totals of them that turn on hidden rows, each with the result a file holds when no row is hidden.</summary>
    static FormulaSession Totals(bool told)
    {
        var builder = new FormulaSession.Builder();
        var data = builder.AddSheet("Data");
        var other = builder.AddSheet("Other");
        for (int i = 0; i < 6; i++) builder.AddCell(data, i, 0, 1, i + 1, null, null);
        builder.AddCell(data, 0, 2, 1, 21, null, "SUBTOTAL(9,A1:A6)");
        builder.AddCell(data, 1, 2, 1, 21, null, "SUBTOTAL(109,A1:A6)");
        builder.AddCell(data, 2, 2, 1, 21, null, "AGGREGATE(9,5,A1:A6)");
        builder.AddCell(data, 3, 2, 1, 21, null, "AGGREGATE(9,4,A1:A6)");
        builder.AddCell(data, 4, 2, 1, 22, null, "C2+1");
        builder.AddCell(other, 0, 0, 1, 21, null, "SUBTOTAL(109,Data!A1:A6)");
        if (told)
        {
            // As the app does when it opens a workbook (WorkbookIO.OpenFormulaSession).
            data.SetHiddenRows([], false);
            other.SetHiddenRows([], false);
        }
        return builder.Finish();
    }

    static void HiddenRows()
    {
        const int Data = 0, Other = 1;
        var session = Totals(told: true);
        var data = session.Workbook.Sheets[Data];
        T.Same(session.Differences, 0, "with no row hidden every total agrees with the file");
        T.True(data.GetState(1, 2) is { Held: false, Usable: true }, "a total that leaves rows out is for use");

        // Rows 2 and 3 hidden by hand: the totals that leave hidden rows out leave them out, and what reads one follows.
        var reply = Ask(session, """{"action":"edit","cells":[],"hidden":[[0,false,1,2]]}""");
        Done(reply, "hidden rows are told with an edit that changes no cell");
        Number(reply, Data, 0, 2, 21, "SUBTOTAL(9) counts rows hidden by hand");
        Number(reply, Data, 1, 2, 16, "SUBTOTAL(109) leaves them out");
        Number(reply, Data, 2, 2, 16, "AGGREGATE with option 5 leaves them out");
        Number(reply, Data, 3, 2, 21, "AGGREGATE with option 4 leaves nothing out");
        Number(reply, Data, 4, 2, 17, "the formula that reads a total follows it");
        Number(reply, Other, 0, 0, 16, "a total on another worksheet goes by the hidden rows of the worksheet it reads");
        T.Same(session.Changes, 1L, "telling counts as a change");

        // The same rows with a filter at work: SUBTOTAL(9) leaves them out as well.
        reply = Ask(session, """{"action":"edit","cells":[],"hidden":[[0,true,1,2]]}""");
        Number(reply, Data, 0, 2, 16, "SUBTOTAL(9) leaves out the rows a filter hid");
        Number(reply, Data, 3, 2, 21, "AGGREGATE with option 4 still leaves nothing out");

        // Told the same again, nothing is worked out. Told with a changed cell, both take effect in the one calculation.
        reply = Ask(session, """{"action":"edit","cells":[],"hidden":[[0,true,1,2]]}""");
        T.Same(reply.GetProperty("calculated").GetInt32(), 0, "what the session knew already makes no work");
        reply = Ask(session, """{"action":"edit","cells":[[0,0,3,1,40]],"hidden":[[0,true,1,1],[1,false]]}""");
        Number(reply, Data, 0, 2, 55, "A4 = 40 and only row 2 hidden: 1 + 3 + 40 + 5 + 6");
        Number(reply, Data, 1, 2, 55, "SUBTOTAL(109) the same");
        Number(reply, Data, 3, 2, 57, "AGGREGATE with option 4 counts every row");
        Number(reply, Other, 0, 0, 55, "and the other worksheet's total follows");

        // A row put in above: the session forgets which rows are hidden, and works no such total out until it is told.
        reply = Ask(session, """{"action":"lines","sheet":0,"of":"rows","put":true,"at":0,"count":1,"how":"new"}""");
        Done(reply, "a row is put in");
        T.Same(Cell(reply, Data, 2, 2).GetProperty("e").GetString(), "#UNSUPPORTED!", "SUBTOTAL(109) is not worked out once rows have moved");
        T.Same(Cell(reply, Other, 0, 0).GetProperty("e").GetString(), "#UNSUPPORTED!", "nor the total that reads this worksheet from another");
        Number(reply, Data, 4, 2, 57, "AGGREGATE with option 4 does not turn on hidden rows, and is worked out");
        reply = Ask(session, """{"action":"edit","cells":[],"hidden":[[0,true,2,2]]}""");
        Number(reply, Data, 2, 2, 55, "told again, it is worked out");
        Number(reply, Other, 0, 0, 55, "on the other worksheet too");

        // Taken back with the hidden rows told in the same request: nothing is left not worked out in between.
        reply = Ask(session, """{"action":"lines","sheet":0,"of":"rows","put":true,"at":0,"count":1,"how":"undo","hidden":[[0,true,1,1]]}""");
        Done(reply, "the row is taken back, and the hidden rows are told with it");
        Number(reply, Data, 1, 2, 55, "SUBTOTAL(109) is worked out in the same reply");
        Number(reply, Other, 0, 0, 55, "and the other worksheet's total");

        // Requests that cannot be followed change nothing, and tell nothing.
        string picture = Picture(session);
        string[] bad =
        [
            """{"action":"edit","cells":[],"hidden":7}""",
            """{"action":"edit","cells":[],"hidden":[7]}""",
            """{"action":"edit","cells":[],"hidden":[[7,false]]}""",
            """{"action":"edit","cells":[],"hidden":[[0]]}""",
            """{"action":"edit","cells":[],"hidden":[[0,1,2,3]]}""",
            """{"action":"edit","cells":[],"hidden":[[0,false,3]]}""",
            """{"action":"edit","cells":[],"hidden":[[0,false,3,1]]}""",
            """{"action":"edit","cells":[],"hidden":[[0,false,-1,1]]}""",
            """{"action":"edit","cells":[],"hidden":[[0,false,0,1048576]]}""",
            """{"action":"edit","cells":[],"hidden":[[0,false,1.5,2]]}""",
            // One worksheet told twice.
            """{"action":"edit","cells":[],"hidden":[[0,false],[0,true]]}""",
            // The second worksheet told is not there: the first is not told either, and the cell is not changed.
            """{"action":"edit","cells":[[0,0,0,1,99]],"hidden":[[0,false],[5,false]]}""",
            // A cell that cannot be read: the hidden rows are not told either.
            """{"action":"edit","cells":[[9,0,0,1,10]],"hidden":[[0,false]]}""",
            // Rows that cannot be moved: nor here.
            """{"action":"lines","sheet":0,"of":"cells","put":true,"at":0,"count":1,"how":"new","hidden":[[0,false]]}""",
            // Hidden rows are told with an edit or with rows and columns, and with nothing else.
            """{"action":"release","hidden":[[0,false]]}""",
            """{"action":"sheets","list":[[0,"Data"],[1,"Other"]],"hidden":[[0,false]]}""",
            """{"action":"all","hidden":[[0,false]]}""",
        ];
        foreach (string request in bad) Refused(session, request, picture);
        reply = Ask(session, """{"action":"edit","cells":[]}""");
        T.Same(reply.GetProperty("calculated").GetInt32(), 0, "none of the refused requests told the session anything");

        // A new worksheet is empty, and the session takes it so: a total of its cells is worked out without more.
        Done(Ask(session, """{"action":"sheets","list":[[0,"Data"],[1,"Other"],[2,"New"]]}"""), "a worksheet is added");
        reply = Ask(session, """{"action":"edit","cells":[[2,0,0,1,7],[0,4,0,0,null,null,"SUBTOTAL(109,New!A1:A3)","o"]]}""");
        Number(reply, Data, 0, 4, 7, "a total of the new worksheet's cells");

        // A session that was never told works none of them out: the file's results stay, for viewing only.
        var untold = Totals(told: false);
        var sheet = untold.Workbook.Sheets[Data];
        T.Same(sheet.GetNumber(1, 2), 21.0, "never told, the file's result stays");
        T.True(sheet.GetState(1, 2) is { Held: false, Usable: false }, "for viewing only, and not on hold");
        T.Same(untold.Differences, 0, "what is not worked out cannot differ from the file");
        T.True(untold.Workbook.NotCalculated.Any(why => why.Contains("hidden rows")), "and the session says what it was not told");
        reply = Ask(untold, """{"action":"edit","cells":[[0,0,0,1,10]]}""");
        T.Same(Cell(reply, Data, 1, 2).GetProperty("e").GetString(), "#UNSUPPORTED!", "once a cell it reads has changed, it shows as not worked out");
        Number(reply, Data, 3, 2, 30, "AGGREGATE with option 4 needs no telling");

        // The file's hidden rows and filters, from the reader's reply. Worksheet F has a filter at work and H has rows
        // hidden by hand; columns are hidden on F too, which no calculation turns on. One total of H is saved wrong.
        string numbers = string.Concat(Enumerable.Range(0, 6).Select(i => "{\"col\":0,\"row\":" + i + ",\"text\":\"" + (i + 1) + "\",\"kind\":\"number\",\"formula\":\"\"},"));
        string f = """
            {"name":"F","rows":6,"columns":3,"hidden":false,"hiddenSpans":[{"columns":true,"first":4,"last":5},{"columns":false,"first":1,"last":2}],"cells":[NUMBERS
              {"col":2,"row":0,"text":"16","kind":"number","formula":"SUBTOTAL(9,A1:A6)"},
              {"col":2,"row":1,"text":"16","kind":"number","formula":"SUBTOTAL(109,A1:A6)"},
              {"col":2,"row":2,"text":"","kind":"blank","formula":"SUBTOTAL(9,A1:A6)"}]}
            """.Replace("NUMBERS", numbers);
        string h = """
            {"name":"H","rows":6,"columns":3,"hidden":false,"hiddenSpans":[{"columns":false,"first":1,"last":2}],"cells":[NUMBERS
              {"col":2,"row":0,"text":"21","kind":"number","formula":"SUBTOTAL(9,A1:A6)"},
              {"col":2,"row":1,"text":"16","kind":"number","formula":"SUBTOTAL(109,A1:A6)"},
              {"col":2,"row":2,"text":"21","kind":"number","formula":"SUBTOTAL(109,A1:A6)"},
              {"col":2,"row":3,"text":"","kind":"blank","formula":"SUBTOTAL(9,A1:A6)"},
              {"col":2,"row":4,"text":"","kind":"blank","formula":"SUBTOTAL(109,A1:A6)"}]}
            """.Replace("NUMBERS", numbers);
        const string calculation = """
            "calculation":{"mode":"auto","names":[],"activeFilters":["F"]}
            """;
        string sheets = "\"sheets\":[" + f + "," + h + "]";
        string sheetsFirst = "{\"id\":\"x\",\"name\":\"t.xlsx\"," + sheets + "," + calculation + "}";
        string calculationFirst = "{\"id\":\"x\",\"name\":\"t.xlsx\"," + calculation + "," + sheets + "}";
        var fromFile = FormulaSession.FromReaderReply(Encoding.UTF8.GetBytes(sheetsFirst), out string? reason);
        T.True(fromFile != null && reason == null, "a session from a reply with hidden rows and a filter");
        var filtered = fromFile!.Workbook.Sheets[0];
        var byHand = fromFile.Workbook.Sheets[1];
        T.Same(filtered.GetNumber(0, 2), 16.0, "F!C1: a filter is at work, and SUBTOTAL(9) leaves its hidden rows out");
        T.Same(filtered.GetNumber(1, 2), 16.0, "F!C2: SUBTOTAL(109) too");
        T.Same(filtered.GetNumber(2, 2), 16.0, "F!C3 came without a result, and is worked out by the hidden rows of the file");
        T.True(filtered.GetState(0, 2) is { Held: false, Usable: true }, "a total that agrees with the file is for use");
        T.Same(byHand.GetNumber(0, 2), 21.0, "H!C1: rows hidden by hand count for SUBTOTAL(9)");
        T.Same(byHand.GetNumber(1, 2), 16.0, "H!C2: and not for SUBTOTAL(109)");
        T.Same(byHand.GetNumber(3, 2), 21.0, "H!C4 came without a result: SUBTOTAL(9) with no filter at work counts every row");
        T.Same(byHand.GetNumber(4, 2), 16.0, "H!C5 came without a result: SUBTOTAL(109) leaves the hidden rows out");
        T.Same(fromFile.Differences, 1, "one saved total is not what the hidden rows make it");
        T.True(byHand.GetState(2, 2).Held && byHand.GetNumber(2, 2) == 21.0, "H!C3 differs from the file: on hold, with the file's value");
        var other = FormulaSession.FromReaderReply(Encoding.UTF8.GetBytes(calculationFirst), out _);
        T.True(other != null && Picture(other) == Picture(fromFile), "the same whether the reply names the filters before the worksheets or after");
        var (formulas, same) = BuilderAgainstJson(Encoding.UTF8.GetBytes(sheetsFirst));
        T.True(formulas == 8 && same, "and the same as from the cells handed over in memory, told as the app tells them");

        // A list of hidden rows that cannot be read: nothing is told of that worksheet, and nothing is guessed.
        string unread = sheetsFirst.Replace("\"hiddenSpans\":[{\"columns\":false,\"first\":1,\"last\":2}]", "\"hiddenSpans\":[{\"first\":1,\"last\":2}]");
        T.True(unread != sheetsFirst, "the reply was changed for the test");
        var partly = FormulaSession.FromReaderReply(Encoding.UTF8.GetBytes(unread), out _)!;
        T.True(partly.Workbook.Sheets[0].HiddenRowsKnown && !partly.Workbook.Sheets[1].HiddenRowsKnown, "only the worksheet whose list could not be read is left untold");
        T.Same(partly.Differences, 0, "its totals are not worked out, so none is found to differ");
        T.True(partly.Workbook.Sheets[1].GetState(2, 2) is { Held: false, Usable: false } && partly.Workbook.Sheets[1].GetNumber(2, 2) == 21.0,
            "and the file's results stay, for viewing only, the wrong one among them");
        T.True(partly.Workbook.Sheets[1].GetValue(4, 2).IsError, "a total that came without a result has none");
        T.Same(partly.Workbook.Sheets[0].GetNumber(2, 2), 16.0, "the worksheet whose list was read is worked out as before");
    }

    // ---- real replies: the cells handed over in memory give the same session as the JSON ----

    static readonly string[] Kinds = ["blank", "number", "text", "datetime", "timespan", "boolean", "error"];

    /// <summary>
    /// The app hands the reader's cells to the session in memory (FormulaSession.Builder); the tests elsewhere load the
    /// reader's JSON. Both must give the same workbook: every formula result, mark for mark.
    /// </summary>
    /// <summary>
    /// The reader leaves out a cell that holds nothing, so a cell it lists without a value holds an empty text, which
    /// Excel does not take for an empty cell. A formula whose saved result is an empty text is marked "savedEmpty".
    /// </summary>
    static void EmptyText()
    {
        const string reply = """
            {"id":"x","name":"Empty.xlsx","sheets":[{"name":"Data","rows":6,"columns":4,"cells":[
              {"col":0,"row":0,"text":"","kind":"blank"},
              {"col":0,"row":1,"text":"4","kind":"number"},
              {"col":1,"row":0,"text":"FALSE","kind":"boolean","formula":"ISBLANK(A1)"},
              {"col":1,"row":1,"text":"TRUE","kind":"boolean","formula":"ISBLANK(A3)"},
              {"col":1,"row":2,"text":"2","kind":"number","formula":"COUNTA(A1:A3)"},
              {"col":1,"row":3,"text":"#VALUE!","kind":"error","formula":"A1+1"},
              {"col":1,"row":4,"text":"1","kind":"number","formula":"A3+1"},
              {"col":1,"row":5,"text":"4","kind":"number","formula":"SUM(A1:A3)"},
              {"col":2,"row":0,"text":"","kind":"blank","formula":"IF(A2>3,\"\",\"low\")","savedEmpty":true},
              {"col":2,"row":1,"text":"","kind":"blank","formula":"A2*2"},
              {"col":2,"row":2,"text":"TRUE","kind":"boolean","formula":"A1=\"\""}
            ]}],"formulaCount":9,"cellCount":11}
            """;
        byte[] utf8 = Encoding.UTF8.GetBytes(reply);
        var session = FormulaSession.FromReaderReply(utf8, out _)!;
        var sheet = session.Workbook.Sheets[0];
        T.True(sheet.GetValue(0, 0).IsText && sheet.GetValue(0, 0).Text.Length == 0, "the cell listed without a value holds an empty text");
        T.Same(session.Differences, 0, "every saved result agrees: the empty text is not blank, is counted, and cannot be added to");
        T.Same(session.SavedResults, 8, "the empty saved result counts as a saved result; the formula saved without one does not");
        var counts = session.Count();
        T.Same(counts.Confirmed, 9L, "all nine results stand");
        T.True(sheet.GetValue(0, 2).IsText && sheet.GetValue(0, 2).Text.Length == 0 && sheet.GetState(0, 2).FromFile, "the empty saved result was checked and kept");
        T.Same(sheet.GetValue(1, 2).Number, 8.0, "the formula saved without a result was worked out");
        // The same cells handed over in memory.
        var (formulas, same) = BuilderAgainstJson(utf8);
        T.Same(formulas, 9, "formulas handed over in memory");
        T.True(same, "the cells handed over in memory give the same results and marks");
        // The user empties the cell: then it is an empty cell.
        var reply2 = Ask(session, """{"action":"edit","cells":[[0,0,0,0]]}""");
        T.True(Cell(reply2, 0, 0, 1).GetProperty("b").GetBoolean(), "ISBLANK of the emptied cell");
        Number(reply2, 0, 2, 1, 1, "COUNTA once the cell is empty");
        Number(reply2, 0, 3, 1, 1, "A1+1 once the cell is empty");
    }

    public static (int Formulas, bool Same) BuilderAgainstJson(byte[] replyJson, FormulaKind withoutRegion = FormulaKind.Ordinary)
    {
        var fromJson = FormulaSession.FromReaderReply(replyJson, out _, withoutRegion);
        if (fromJson == null) return (0, true);
        using var document = JsonDocument.Parse(replyJson);
        var builder = new FormulaSession.Builder();
        var root = document.RootElement;
        // As the app does it (WorkbookIO.OpenFormulaSession): the worksheets on which the file has a filter at work, and
        // below, the rows each worksheet hides.
        var filteredSheets = new HashSet<string>(StringComparer.Ordinal);
        if (root.TryGetProperty("calculation", out var said) && said.ValueKind == JsonValueKind.Object &&
            said.TryGetProperty("activeFilters", out var filterList) && filterList.ValueKind == JsonValueKind.Array)
            foreach (var filterName in filterList.EnumerateArray())
                if (filterName.GetString() is { } filterText) filteredSheets.Add(filterText);
        // The JSON loader defines names as it meets them, which is after the sheets; the order does not matter to either.
        foreach (var sheetJson in root.GetProperty("sheets").EnumerateArray())
        {
            var sheet = builder.AddSheet(sheetJson.GetProperty("name").GetString()!);
            var hiddenRows = new List<(int, int)>();
            if (sheetJson.TryGetProperty("hiddenSpans", out var spans) && spans.ValueKind == JsonValueKind.Array)
                foreach (var span in spans.EnumerateArray())
                    if (!span.GetProperty("columns").GetBoolean()) hiddenRows.Add((span.GetProperty("first").GetInt32(), span.GetProperty("last").GetInt32()));
            sheet.SetHiddenRows(hiddenRows, filteredSheets.Contains(sheet.Name));
            // As the app does it (WorkbookIO.OpenFormulaSession): the formula at the head of a region is of the region's kind.
            var regions = new Dictionary<(int, int), (FormulaKind Kind, int Rows, int Cols)>();
            if (sheetJson.TryGetProperty("formulaRegions", out var regionList) && regionList.ValueKind == JsonValueKind.Array)
                foreach (var region in regionList.EnumerateArray())
                {
                    int firstRow = region.GetProperty("firstRow").GetInt32(), lastRow = region.GetProperty("lastRow").GetInt32();
                    int firstColumn = region.GetProperty("firstColumn").GetInt32(), lastColumn = region.GetProperty("lastColumn").GetInt32();
                    var entry = lastRow >= firstRow && lastColumn >= firstColumn
                        ? (FormulaSession.RegionKind(region.TryGetProperty("arrayKind", out var arrayKind) ? arrayKind.GetString() : null), lastRow - firstRow + 1, lastColumn - firstColumn + 1)
                        : (FormulaKind.NotRead, 1, 1);
                    if (!regions.TryAdd((firstRow, firstColumn), entry)) regions[(firstRow, firstColumn)] = (FormulaKind.NotRead, 1, 1);
                }
            foreach (var cell in sheetJson.GetProperty("cells").EnumerateArray())
            {
                string kindName = cell.GetProperty("kind").GetString()!, text = cell.GetProperty("text").GetString() ?? "";
                int kind = Array.IndexOf(Kinds, kindName);
                if (kind < 0) kind = 2;
                // The reader holds a number as a number; its JSON gives the digits.
                double number = kind == 1 && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : double.NaN;
                int row = cell.GetProperty("row").GetInt32(), col = cell.GetProperty("col").GetInt32();
                var formulaKind = regions.TryGetValue((row, col), out var named) ? named : (Kind: withoutRegion, Rows: 1, Cols: 1);
                builder.AddCell(sheet, row, col, kind, number, text,
                    cell.TryGetProperty("formula", out var formula) ? formula.GetString() : null,
                    savedEmptyText: cell.TryGetProperty("savedEmpty", out var savedEmpty) && savedEmpty.ValueKind == JsonValueKind.True,
                    formulaKind: formulaKind.Kind, rows: formulaKind.Rows, cols: formulaKind.Cols);
            }
        }
        if (root.TryGetProperty("calculation", out var calculation) && calculation.TryGetProperty("names", out var names) && names.ValueKind == JsonValueKind.Array)
            foreach (var name in names.EnumerateArray())
                if (name.TryGetProperty("name", out var n) && name.TryGetProperty("formula", out var f) && n.GetString() is { Length: > 0 } nameText && f.GetString() is { Length: > 0 } formulaText)
                    builder.DefineName(nameText, formulaText);
        var fromCells = builder.Finish();
        byte[] one = All(fromJson), other = All(fromCells);
        return (fromCells.FormulaCells, one.AsSpan().SequenceEqual(other) && fromJson.Differences == fromCells.Differences && fromJson.Count() == fromCells.Count());

        static byte[] All(FormulaSession session)
        {
            var buffer = new ArrayBufferWriter<byte>();
            session.Handle("""{"action":"all"}"""u8, buffer);
            // The reply ends with the time it took, which is not the workbook's.
            string text = Encoding.UTF8.GetString(buffer.WrittenSpan);
            return Encoding.UTF8.GetBytes(text[..text.LastIndexOf(",\"ms\":", StringComparison.Ordinal)]);
        }
    }
}
