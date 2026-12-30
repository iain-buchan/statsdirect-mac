using System.Text;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// The text of formulas when rows or columns are put in or taken out, and when a worksheet is renamed or deleted
/// (StructureText). Three kinds of check:
///
/// The rules themselves, against recorded answers for some 4,000 formulas and names (reference-structure.txt), which
/// are to be replaced by Excel's own. Two differences from them are known. One is listed in <see cref="Cases"/>
/// (spaces round a range's colon). The other is spelling only: when a worksheet is renamed or deleted, the recorded
/// answers write every reference to it anew in Excel's spelling, with the new name always in quotation marks
/// (sheet1!b$3:$E2 becomes 'New'!B2:$E$3, or #REF!B2:$E$3), where this engine puts the new name or #REF! in, leaves
/// the cells as they were written, and writes the name plain where Excel does (New!b$3:$E2).
///
/// Taking a change back: the engine changes the formulas it holds, and must give each back exactly. So any change
/// followed by its opposite leaves any text as it was, to the letter; changes to two worksheets may be taken back in
/// either order; and any history of changes, taking back and making again reads the same as making the changes that
/// are in force afresh.
///
/// And that the rewriting and the parser agree on what a reference is.
/// </summary>
static class StructureTextTests
{
    public static void All()
    {
        T.Run("formula text when rows and columns move: the rules, case by case", Cases);
        T.Run("formula text when rows and columns move, beside recorded answers", BesideRecorded);
        T.Run("a change and its opposite leave every formula as it was, to the letter", GivenBack);
        T.Run("changes to two worksheets are taken back in either order", TwoSheets);
        T.Run("any history of changes reads as the changes in force made afresh", Histories);
        T.Run("a formula filled down a column is one formula again between the rows where a change treats it differently", FilledDown);
        T.Run("the rewriting finds the references the parser reads", SameAsParser);
        T.Run("the parser reads what the rewriting remembers", ParserReads);
    }

    const int Rows = Sheet.MaxRows, Cols = Sheet.MaxColumns;

    static LineChange RowsIn(int at, int count, int id = 1, string sheet = "Sheet1") => new(sheet, rows: true, insert: true, at, count, id);
    static LineChange RowsOut(int at, int count, int id = 1, string sheet = "Sheet1") => new(sheet, rows: true, insert: false, at, count, id);
    static LineChange ColumnsIn(int at, int count, int id = 1, string sheet = "Sheet1") => new(sheet, rows: false, insert: true, at, count, id);
    static LineChange ColumnsOut(int at, int count, int id = 1, string sheet = "Sheet1") => new(sheet, rows: false, insert: false, at, count, id);

    /// <summary>The text as the engine keeps it after the change.</summary>
    static string Kept(string text, bool home, in LineChange step, bool ofName = false)
    {
        bool moved = false;
        return StructureText.Rewrite(text, home, step, ofName, ref moved) ?? text;
    }

    /// <summary>The text as the user reads it after the change.</summary>
    static string Read(string text, bool home, in LineChange step, bool ofName = false) => StructureText.Shown(Kept(text, home, step, ofName));

    static void Is(string text, bool home, in LineChange step, string expected, bool ofName = false)
    {
        string kept = Kept(text, home, step, ofName), read = StructureText.Shown(kept);
        T.Same(read, expected, $"{text} after {Say(step)}");
        // Whatever the change did, its opposite gives the text back.
        T.Same(Kept(kept, home, step.Back(step.Id + 1), ofName), text, $"{text} after {Say(step)} and back");
    }

    static string Say(in LineChange step) =>
        $"{(step.Insert ? "putting in" : "taking out")} {step.Count} {(step.Rows ? "rows" : "columns")} at {(step.Rows ? (step.At + 1).ToString() : Letters(step.At))} of {step.SheetName}";

    static string Letters(int col)
    {
        string s = "";
        for (col++; col > 0; col = (col - 1) / 26) s = (char)('A' + (col - 1) % 26) + s;
        return s;
    }

    // ---- the rules ----

    static void Cases()
    {
        var rowsIn = RowsIn(4, 2);          // two rows before row 5
        var rowsOut = RowsOut(4, 2);        // rows 5 and 6
        var columnIn = ColumnsIn(0, 1);     // a column before A
        var columnOut = ColumnsOut(0, 1);   // column A

        // A reference after the line moves, a range across it grows, other worksheets are left alone.
        Is("SUM(A1:A10)+Data!B3+'My Sheet'!$C$4", true, rowsIn, "SUM(A1:A12)+Data!B3+'My Sheet'!$C$4");
        Is("SUM(A5:A6)+A5+A5#", true, rowsIn, "SUM(A7:A8)+A7+A7#");
        // Whole columns keep their rows; the rows and the columns of B$5:A1 are ordered apart, each with its dollar sign.
        Is("A:A+$3:$4+B$5:A1", true, rowsIn, "A:A+$3:$4+A1:B$7");
        // From another worksheet only the references that name the changed one move. Pushed off the sheet, a cell is lost.
        Is("Sheet1!A5+Sheet1!A1:A6+SUM(Sheet1!5:6)+Sheet1!A1048575+A5", false, rowsIn, "Sheet1!A7+Sheet1!A1:A8+SUM(Sheet1!7:8)+Sheet1!#REF!+A5");
        Is("sheet1!A5+'SHEET1'!A5+Sheet10!A5", false, rowsIn, "sheet1!A7+'SHEET1'!A7+Sheet10!A5");

        // Taken out: what lay wholly in the rows is lost, a range loses the rows, and what lay below moves up.
        Is("SUM(A5:A6)+A5+A5#+A7", true, rowsOut, "SUM(#REF!)+#REF!+#REF!#+A5");
        Is("A:A+$3:$4+B$5:A1+A1:A10", true, rowsOut, "A:A+$3:$4+A1:B$4+A1:A8");
        Is("Sheet1!A5+Sheet1!A1:A6+SUM(Sheet1!5:6)+Sheet1!A1048575", false, rowsOut, "Sheet1!#REF!+Sheet1!A1:A4+SUM(Sheet1!#REF!)+Sheet1!A1048573");
        // A range that ends on the sheet's last row goes on ending there.
        Is("SUM(A3:A1048576)", true, rowsOut, "SUM(A3:A1048576)");
        Is("SUM(A6:A1048576)", true, rowsOut, "SUM(A5:A1048576)");

        Is("A1+1", true, columnIn, "B1+1");
        Is("A:A+$3:$4+B$5:A1", true, columnIn, "B:B+$3:$4+B1:C$5");
        Is("A1+1", true, columnOut, "#REF!+1");
        Is("A:A+$3:$4+B$5:A1", true, columnOut, "#REF!+$3:$4+A1:A$5");
        // A range over every row, written out, is written as whole columns once it changes.
        Is("SUM($B$1:$B$1048576)", true, columnIn, "SUM($C:$C)");

        // What is not a reference of this workbook stays: text, a table's column, another workbook, a range through worksheets.
        Is("\"A5\"&A5", true, rowsIn, "\"A5\"&A7");
        Is("Table1[A5]+A5", true, rowsIn, "Table1[A5]+A7");
        Is("[1]Sheet1!A5+A5", true, rowsIn, "[1]Sheet1!A5+A7");
        Is("Sheet1:Data!A5+A5", true, rowsIn, "Sheet1:Data!A5+A7");
        Is("Data:Sheet1!A5+2024:Sheet1!A5+'Q1:Sheet1'!A5+A5", true, rowsIn, "Data:Sheet1!A5+2024:Sheet1!A5+'Q1:Sheet1'!A5+A7");
        Is("SUM('Q1':Sheet1!A5)+SUM(XFE1:Sheet1!A5)+SUM(R1C1:Sheet1!A5)+SUM(A1048577:Sheet1!A5)", true, rowsIn, "SUM('Q1':Sheet1!A5)+SUM(XFE1:Sheet1!A5)+SUM(R1C1:Sheet1!A5)+SUM(A1048577:Sheet1!A5)");
        // A range that begins with a cell or a function and ends at a cell with its worksheet's name is none of these.
        Is("SUM(Q5:Sheet1!A5)+SUM($Q$5:'Sheet1'!A5:B6)+SUM(FY2023:FY2024!A5)", true, rowsIn, "SUM(Q7:Sheet1!A7)+SUM($Q$7:'Sheet1'!A7:B8)+SUM(FY2025:FY2024!A5)");
        Is("SUM(A5:Sheet1!B9)+SUM(A5:Data!B9)", true, rowsIn, "SUM(A7:Sheet1!B11)+SUM(A7:Data!B9)");
        Is("SUM(A5:Sheet1!B9,INDEX(A5:A9,1):Sheet1!B9)", true, RowsOut(4, 1), "SUM(#REF!:Sheet1!B8,INDEX(A5:A8,1):Sheet1!B8)");
        Is("LOG10(A5)+A5B(1)+N5.5", true, rowsIn, "LOG10(A7)+A5B(1)+N5.5");

        // A reference that changes is written as Excel writes it; one that does not keeps its spelling.
        Is("a5+a1+ sheet1!$a$5", true, rowsIn, "A7+a1+ sheet1!$A$7");
        // The one difference from the recorded answers. With spaces round the colon those have two cells joined by an
        // operator and move each (sum( a1 : A12 ), and sum( a1 : #REF! ) where the last cell is taken out); this
        // engine's parser reads one range, so the range moves as one. Excel itself writes no such spaces.
        Is("sum( a1 : a10 )", true, rowsIn, "sum( A1:A12 )");
        Is("sum( a1 : a5 )", true, rowsOut, "sum( A1:A4 )");

        // What a name refers to: an edge without a dollar sign is a distance from the cell that uses the name, and
        // stays; an edge with one moves, by itself when the other is a distance.
        Is("Sheet1!$A$1:$A$10", false, rowsIn, "Sheet1!$A$1:$A$12", ofName: true);
        Is("Sheet1!A5", false, rowsIn, "Sheet1!A5", ofName: true);
        Is("Sheet1!$A$5:A9", false, rowsIn, "Sheet1!$A$7:A9", ofName: true);
        Is("Sheet1!$A$5:A9", false, rowsOut, "Sheet1!#REF!", ofName: true);
        Is("Sheet1!$A$5:A9", false, columnIn, "Sheet1!A$5:$B9", ofName: true);
        Is("Sheet1!$A$1:$A$10", false, columnOut, "Sheet1!#REF!", ofName: true);

        // What is kept, to the letter: a lost reference between its marks with the number of the change, and a
        // reference of another spelling with what is left of it first.
        T.Same(Kept("A5+1", true, RowsOut(4, 2, id: 7)), Memo.Open + "D7" + Memo.Break + "A5" + Memo.Close + "+1", "a lost reference as it is kept");
        T.Same(Kept("a7", true, RowsOut(4, 2, id: 7)), Memo.Open + "C7" + Memo.Break + "A5" + Memo.Break + "a7" + Memo.Close, "a moved reference of another spelling as it is kept");
        T.Same(Kept("A7", true, RowsOut(4, 2, id: 7)), "A5", "a moved reference in Excel's spelling needs nothing kept");
        // A range cut short and then lost: both come back, in turn.
        string cut = Kept("SUM(A5:A8)", true, RowsOut(4, 2, id: 1));
        T.Same(StructureText.Shown(cut), "SUM(A5:A6)", "a range that lost its first rows");
        string lost = Kept(cut, true, RowsOut(4, 2, id: 2));
        T.Same(StructureText.Shown(lost), "SUM(#REF!)", "and then the rest");
        T.Same(Kept(lost, true, RowsOut(4, 2, id: 2).Back(3)), cut, "the second deletion taken back");
        T.Same(Kept(cut, true, RowsOut(4, 2, id: 1).Back(4)), "SUM(A5:A8)", "and the first");

        // A worksheet renamed: every reference to it; text stays. The name is in quotation marks where it needs them.
        T.Same(StructureText.Renamed("Sheet1!A1+'Sheet1'!B2+sheet1!C3#+Data!A1+\"Sheet1!A1\"+Sheet1!#REF!+Sheet10!A1", "Sheet1", "New one"),
            "'New one'!A1+'New one'!B2+'New one'!C3#+Data!A1+\"Sheet1!A1\"+'New one'!#REF!+Sheet10!A1", "a worksheet renamed");
        T.Same(StructureText.Renamed("Sheet1!A1", "Sheet1", "Tom's"), "'Tom''s'!A1", "an apostrophe in the new name is doubled");
        T.Same(StructureText.Renamed("'Tom''s'!A1+1", "Tom's", "Sheet1"), "Sheet1!A1+1", "and read back");
        foreach (string plain in new[] { "Sheet1", "Data", "Plain", "Results_2", "ABCD1", "R2D2", "Cost", "Rate", "x" })
            T.Same(StructureText.BeforeMark(plain), plain, "a name that needs no quotation marks: " + plain);
        foreach (string quoted in new[] { "My Sheet", "2024", "_a", "A1", "q7", "XFD1048576", "ABC123", "R", "c", "RC", "R1C1", "r2c", "RC5", "TRUE", "false", "Data.1", "Año", "a-b", "Tom's" })
            T.Same(StructureText.BeforeMark(quoted), StructureText.Quoted(quoted), "a name that gets quotation marks: " + quoted);
        T.Same(StructureText.Renamed("SUM(Sheet1:Data!A1)+SUM('Data:Sheet1'!A1)+[1]Sheet1!A1", "Sheet1", "S 2"), "SUM('S 2:Data'!A1)+SUM('Data:S 2'!A1)+[1]Sheet1!A1", "the ends of a range through worksheets");
        T.Same(StructureText.Renamed("Data!A1+A5", "Sheet1", "New"), null, "nothing names the worksheet");
        // What is remembered is renamed too, so that it comes back under the new name.
        string remembered = Kept("Sheet1!A5+1", false, RowsOut(4, 2, id: 3));
        string renamed = StructureText.Renamed(remembered, "Sheet1", "New")!;
        T.Same(StructureText.Shown(renamed), "New!#REF!+1", "a lost reference on a renamed worksheet");
        T.Same(Kept(renamed, false, RowsOut(4, 2, id: 3, sheet: "New").Back(4)), "New!A5+1", "comes back under the new name");

        // A worksheet deleted: #REF! where its name stood, as Excel writes it.
        T.Same(StructureText.WithoutSheet("Sheet1!A5+'Sheet1'!A1:A6+SUM(Sheet1!5:6)+Data!A1+Sheet1!#REF!", "Sheet1"), "#REF!A5+#REF!A1:A6+SUM(#REF!5:6)+Data!A1+#REF!#REF!", "a worksheet deleted");
        T.Same(StructureText.WithoutSheet("Data!A1+A5", "Sheet1"), null, "nothing names the deleted worksheet");
    }

    // ---- beside recorded answers ----

    static void BesideRecorded()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "reference-structure.txt");
        int compared = 0, changes = 0;
        var differ = new List<string>();
        string kind = "";
        LineChange step = default;
        string newName = "";
        foreach (string line in File.ReadLines(path))
        {
            string[] parts = line.Split('\t');
            if (parts[0] == "op")
            {
                changes++;
                kind = parts[1];
                if (kind is "rows" or "columns") step = new LineChange("Sheet1", kind == "rows", parts[2] == "insert", int.Parse(parts[3]), int.Parse(parts[4]), id: 1);
                else if (kind == "rename") newName = parts[2];
                continue;
            }
            bool ofName = parts[0] == "n";
            // A formula stands on Sheet1 and on Data; a name stands on no worksheet.
            for (int i = 2; i < parts.Length; i++)
            {
                if (parts[i] == "-" && kind == "gone") continue;
                bool home = !ofName && i == 2;
                string here = kind switch
                {
                    "rename" => StructureText.Renamed(parts[1], "Sheet1", newName) ?? parts[1],
                    "gone" => StructureText.WithoutSheet(parts[1], "Sheet1") ?? parts[1],
                    _ => Read(parts[1], home, step, ofName),
                };
                compared++;
                // A renamed or deleted worksheet: the same references, whatever their spelling (see the summary above).
                if (kind == "rename" && PlainNames(Spelled(here)) == PlainNames(Spelled(parts[i]))) continue;
                if (kind == "gone" && Spelled(StructureText.WithoutSheet(Spelled(parts[1]), "Sheet1") ?? parts[1]) == Spelled(parts[i])) continue;
                if (here != parts[i] && differ.Count < 40) differ.Add($"{(ofName ? "name" : home ? "on Sheet1" : "on Data")}, {(kind is "rows" or "columns" ? Say(step) : kind)}: {parts[1]}  here {here}  there {parts[i]}");
                else if (here != parts[i]) differ.Add("");
            }
        }
        T.Note($"{compared} rewritten formulas and names compared with the recorded ones, in {changes} changes.");
        foreach (string each in differ.Where(d => d.Length > 0)) T.Note("differs: " + each);
        T.Same(differ.Count, 0, "formulas rewritten differently from the recorded ones");
        T.True(compared > 3500, "the reference file is short");
    }

    /// <summary>The text with every reference in Excel's spelling: capital letters, and the corners in order.</summary>
    static string Spelled(string text)
    {
        var s = new StringBuilder(text.Length + 8);
        int copied = 0;
        var reader = new ReferenceReader(text);
        while (reader.Next(out var found))
        {
            if (found.IsMemo) continue;
            var r = found.Ref;
            s.Append(text, copied, r.BodyStart - copied);
            StructureText.Encode(s, r);
            if (r.Spill) s.Append('#');
            copied = r.End;
        }
        return s.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>The text with each worksheet's name written plain where it may be: 'Plain'!A1 as Plain!A1.</summary>
    static string PlainNames(string text)
    {
        StringBuilder? result = null;
        int copied = 0;
        var t = new Tokenizer(text);
        while (t.Kind != TokenKind.End)
        {
            if (t.Kind != TokenKind.QuotedName) { t.Next(); continue; }
            var name = t;
            t.Next();
            if (!t.IsOp('!')) continue;
            string written = StructureText.BeforeMark(name.QuotedNameValue());
            if (written[0] == '\'') continue;
            result ??= new StringBuilder(text.Length);
            result.Append(text, copied, name.Start - copied).Append(written);
            copied = name.Start + name.Length;
        }
        return result?.Append(text, copied, text.Length - copied).ToString() ?? text;
    }

    // ---- made-up formulas ----

    sealed class Maker(int seed)
    {
        readonly Random random = new(seed);
        static readonly string[] Prefixes = ["", "", "", "", "Sheet1!", "Sheet1!", "'Sheet1'!", "sheet1!", "Data!", "Data!", "'My Sheet'!", "Gone!"];

        public int Below(int n) => random.Next(n);
        public bool Chance(double p) => random.NextDouble() < p;
        public TItem Pick<TItem>(IReadOnlyList<TItem> list) => list[random.Next(list.Count)];
        string Dollar() => Chance(0.3) ? "$" : "";

        /// <summary>Lines near a change, at the top of the sheet and at its end: where the rules have their edges.</summary>
        public static List<int> Near(int at, int count, int limit)
        {
            var set = new SortedSet<int> { 0, 1, 2, limit - 3, limit - 2, limit - 1 };
            for (int i = at - 3; i <= at + count + 3; i++) if (i >= 0 && i < limit) set.Add(i);
            for (int i = limit - count - 2; i <= limit - count + 1; i++) if (i >= 0 && i < limit) set.Add(i);
            return [.. set];
        }

        string Cell(IReadOnlyList<int> rows, IReadOnlyList<int> cols) => Dollar() + Letters(Pick(cols)) + Dollar() + (Pick(rows) + 1);

        public string Reference(IReadOnlyList<int> rows, IReadOnlyList<int> cols, bool named = false)
        {
            double kind = random.NextDouble();
            string body = kind < 0.38 ? Cell(rows, cols)
                : kind < 0.76 ? Cell(rows, cols) + ":" + Cell(rows, cols)
                : kind < 0.84 ? Dollar() + Letters(Pick(cols)) + ":" + Dollar() + Letters(Pick(cols))
                : kind < 0.92 ? Dollar() + (Pick(rows) + 1) + ":" + Dollar() + (Pick(rows) + 1)
                : Cell(rows, cols) + (named ? "" : "#");
            if (Chance(0.12)) body = body.ToLowerInvariant();
            return (named ? Pick(Prefixes.Where(p => p.Length > 0).ToArray()) : Pick(Prefixes)) + body;
        }

        public string Formula(IReadOnlyList<int> rows, IReadOnlyList<int> cols)
        {
            string R() => Reference(rows, cols);
            return Below(9) switch
            {
                0 or 1 or 2 => R(),
                3 => $"SUM({R()})+{R()}*2",
                4 => $"IF({R()}>0,{R()},\"A1 and Sheet1!B2 stay\")",
                5 => $"SUM( {R()} , {R()} )",
                6 => $"INDEX({R()},2)&\"x\"",
                7 => $"{R()}+ROW({R()})-COUNT({R()},{R()})",
                _ => $"-{R()}%+LOG10(100)+A1B2C3({R()})",
            };
        }

        public LineChange Change(string sheet, int id)
        {
            bool rows = Chance(0.6), insert = Chance(0.5);
            int limit = rows ? Rows : Cols;
            int count = Pick([1, 1, 2, 3, 7, 40]);
            int at = Chance(0.15) ? limit - count - Below(4) - (insert ? 0 : 0) : Pick([0, 1, 2, 4, 4, 5, 9, 12, 30]);
            if (at < 0) at = 0;
            if (at + count > limit) at = limit - count;
            return new LineChange(sheet, rows, insert, at, count, id);
        }
    }

    static (List<int> Rows, List<int> Cols) Around(in LineChange step)
    {
        List<int> few = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 20];
        return step.Rows
            ? (Maker.Near(step.At, step.Count, Rows), [.. few, Cols - 2, Cols - 1])
            : ([.. few, Rows - 2, Rows - 1], Maker.Near(step.At, step.Count, Cols));
    }

    // ---- a change and its opposite ----

    static void GivenBack()
    {
        var make = new Maker(1);
        int plain = 0, remembering = 0, twice = 0;
        for (int round = 0; round < 6000; round++)
        {
            var step = make.Change("Sheet1", id: 5);
            var (rows, cols) = Around(step);
            bool ofName = round % 5 == 4;
            string text = ofName ? make.Reference(rows, cols, named: true) : make.Formula(rows, cols);
            bool home = !ofName && make.Chance(0.5);

            string after = Kept(text, home, step, ofName);
            T.Same(Kept(after, home, step.Back(6), ofName), text, $"{(ofName ? "name " : "")}{text} after {Say(step)} and back");
            if (Memo.In(after)) remembering++; else plain++;

            // Made again after being taken back, it reads as it read the first time, and comes back again.
            string again = Kept(text, home, new LineChange(step.SheetName, step.Rows, step.Insert, step.At, step.Count, id: 7, restore: 6), ofName);
            T.Same(StructureText.Shown(again), StructureText.Shown(after), $"{text} after {Say(step)}, made a second time");
            T.Same(Kept(again, home, new LineChange(step.SheetName, step.Rows, !step.Insert, step.At, step.Count, id: 8, restore: 7), ofName), text, $"{text} after {Say(step)}, taken back a second time");

            // A second change on top of the first, which may have left things to remember: back in the opposite order.
            var second = make.Change("Sheet1", id: 9);
            string both = Kept(after, home, second, ofName);
            string one = Kept(both, home, second.Back(10), ofName);
            T.Same(one, after, $"{text} after {Say(step)}, then {Say(second)} and back");
            if (Memo.In(after) && both != after) twice++;
        }
        T.Note($"{plain + remembering} formulas and names: {remembering} had something to remember, {twice} of those were changed again on top.");
        T.True(remembering > 500 && twice > 100, "too few cases with something to remember");
    }

    static void TwoSheets()
    {
        var make = new Maker(2);
        for (int round = 0; round < 3000; round++)
        {
            var first = make.Change("Sheet1", id: 1);
            var second = make.Change("Data", id: 2);
            var (rows, cols) = Around(first);
            var (rows2, cols2) = Around(second);
            List<int> allRows = [.. rows, .. rows2], allCols = [.. cols, .. cols2];
            string text = make.Formula(allRows, allCols);
            // The formula stands on Data: its references without a name are to Data.
            string a = Kept(Kept(text, false, first), true, second), b = Kept(Kept(text, true, second), false, first);
            T.Same(a, b, $"{text}: {Say(first)} and {Say(second)}, in either order");
            // The first change taken back while the second stands.
            T.Same(Kept(a, false, first.Back(3)), Kept(text, true, second), $"{text}: {Say(first)} taken back under {Say(second)}");
            T.Same(Kept(Kept(a, false, first.Back(3)), true, second.Back(4)), text, $"{text}: both taken back, the first one first");
        }
    }

    // ---- histories ----

    sealed class Made(LineChange change) { public LineChange Change = change; public int LastId = change.Id; }

    static void Histories()
    {
        var make = new Maker(3);
        string[] sheets = ["Sheet1", "Data"];
        int events = 0, compared = 0;
        for (int round = 0; round < 400; round++)
        {
            // Formulas on Sheet1, on Data, and names; all from the start.
            List<int> rows = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 20, 30, 31, 45, Rows - 3, Rows - 2, Rows - 1];
            List<int> cols = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 13, 30, 31, 45, Cols - 2, Cols - 1];
            var texts = new List<(string Original, int Home, bool OfName)>();
            for (int i = 0; i < 12; i++)
            {
                bool ofName = i >= 10;
                texts.Add((ofName ? make.Reference(rows, cols, named: true) : make.Formula(rows, cols), i % 2, ofName));
            }
            string[] now = [.. texts.Select(t => t.Original)];
            var done = new[] { new List<Made>(), new List<Made>() };
            var undone = new[] { new List<Made>(), new List<Made>() };
            int id = 0;

            void Apply(int sheet, in LineChange step)
            {
                for (int i = 0; i < now.Length; i++) now[i] = Kept(now[i], !texts[i].OfName && texts[i].Home == sheet, step, texts[i].OfName);
            }

            for (int e = 0; e < 14; e++)
            {
                int sheet = make.Below(2);
                int what = make.Below(10);
                if (what < 3 && done[sheet].Count > 0)
                {
                    var last = done[sheet][^1];
                    done[sheet].RemoveAt(done[sheet].Count - 1);
                    var c = last.Change;
                    var back = new LineChange(c.SheetName, c.Rows, !c.Insert, c.At, c.Count, ++id, restore: last.LastId);
                    Apply(sheet, back);
                    last.LastId = id;
                    undone[sheet].Add(last);
                }
                else if (what < 5 && undone[sheet].Count > 0)
                {
                    var last = undone[sheet][^1];
                    undone[sheet].RemoveAt(undone[sheet].Count - 1);
                    var c = last.Change;
                    var again = new LineChange(c.SheetName, c.Rows, c.Insert, c.At, c.Count, ++id, restore: last.LastId);
                    Apply(sheet, again);
                    last.LastId = id;
                    done[sheet].Add(last);
                }
                else
                {
                    var step = make.Change(sheets[sheet], ++id);
                    Apply(sheet, step);
                    done[sheet].Add(new Made(step));
                    undone[sheet].Clear();
                }
                events++;

                // As if the changes in force had been made afresh, worksheet by worksheet.
                for (int i = 0; i < now.Length; i++)
                {
                    string fresh = texts[i].Original;
                    int n = 1000;
                    for (int s = 0; s < 2; s++)
                        foreach (var made in done[s])
                        {
                            var c = made.Change;
                            fresh = Kept(fresh, !texts[i].OfName && texts[i].Home == s, new LineChange(c.SheetName, c.Rows, c.Insert, c.At, c.Count, ++n), texts[i].OfName);
                        }
                    compared++;
                    T.Same(StructureText.Shown(now[i]), StructureText.Shown(fresh), $"{texts[i].Original} after {events} events (round {round}, event {e})");
                }
            }

            // Everything taken back, the worksheets in turn about.
            while (done[0].Count + done[1].Count > 0)
            {
                int sheet = done[0].Count == 0 ? 1 : done[1].Count == 0 ? 0 : make.Below(2);
                var last = done[sheet][^1];
                done[sheet].RemoveAt(done[sheet].Count - 1);
                var c = last.Change;
                Apply(sheet, new LineChange(c.SheetName, c.Rows, !c.Insert, c.At, c.Count, ++id, restore: last.LastId));
            }
            for (int i = 0; i < now.Length; i++) T.Same(now[i], texts[i].Original, $"round {round}: everything taken back");
        }
        T.Note($"{events} changes, takings back and makings again; {compared} formulas compared with the changes made afresh.");
    }

    // ---- filled down ----

    /// <summary>
    /// A column of 100,000 cells with one formula is kept as one formula and a run of rows, and must be again after a
    /// change, without reading each cell. StructureText.Breaks names the rows at which the treatment may change; here
    /// every row between two of them is rewritten by itself and compared with the first row's formula moved down.
    /// </summary>
    static void FilledDown()
    {
        var make = new Maker(5);
        var breaks = new List<int>();
        int stretches = 0, pieces = 0, apart = 0, rowsChecked = 0, rowsApart = 0, wholeRows = 0;
        for (int round = 0; round < 3000; round++)
        {
            var step = make.Change("Sheet1", id: 3);
            var (nearRows, nearCols) = Around(step);
            string text = make.Formula(nearRows, nearCols);
            int row0 = make.Pick(nearRows);
            bool home = make.Chance(0.6);
            string At(int row) => FormulaKey.Shifted(text, row - row0, 0);

            // The stretch of rows round the formula's own in which every reference stays on the sheet. Rows that the
            // change would push off the sheet hold nothing (the change is refused when they do).
            int reach = step.Count + 8, lowest = Math.Max(0, row0 - reach), highest = Math.Min(Rows - 1, row0 + reach);
            if (home && step.Rows && step.Insert) highest = Math.Min(highest, Rows - 1 - step.Count);
            if (row0 > highest) continue;
            int first = row0, last = row0;
            while (first > lowest && !At(first - 1).Contains("#REF!")) first--;
            while (last < highest && !At(last + 1).Contains("#REF!")) last++;
            stretches++;

            breaks.Clear();
            StructureText.Breaks(At(first), first, home, step, breaks);
            var starts = new SortedSet<int>(breaks.Where(b => b > first && b <= last)) { first };
            int[] from = [.. starts];
            for (int i = 0; i < from.Length; i++)
            {
                int p = from[i], q = i + 1 < from.Length ? from[i + 1] - 1 : last;
                // Rows taken out take their formulas with them, as they stand.
                if (home && step.Rows && !step.Insert && p >= step.At && p < step.End) { T.True(q < step.End, "a piece runs out of the rows taken out"); continue; }
                bool movedP = false, movedQ = false;
                string newP = StructureText.Rewrite(At(p), home, step, false, ref movedP) ?? At(p);
                string newQ = StructureText.Rewrite(At(q), home, step, false, ref movedQ) ?? At(q);
                pieces++;
                if (newQ != FormulaKey.Shifted(newP, q - p, 0))
                {
                    // A range that has come to hold every column is written as whole rows (2:$13), and whole rows
                    // this engine holds fast: each row then has its own formula. Rare: the range must end within
                    // the columns put in of the sheet's last column.
                    if (Whole(StructureText.Shown(newP)) > Whole(At(p))) { wholeRows++; continue; }
                    // An edge cut to a fixed row: each row has its own formula, and there are no more of them than rows put in or taken out.
                    apart++;
                    rowsApart += q - p + 1;
                    T.True(step.Rows && q - p + 1 <= step.Count, $"{text} in row {row0 + 1}, {Say(step)}: rows {p + 1} to {q + 1} are not one formula: {StructureText.Shown(newP)} and {StructureText.Shown(newQ)}");
                    continue;
                }
                for (int row = p + 1; row < q; row++)
                {
                    bool moved = false;
                    string here = StructureText.Rewrite(At(row), home, step, false, ref moved) ?? At(row);
                    rowsChecked++;
                    T.Same(here, FormulaKey.Shifted(newP, row - p, 0), $"{text} in row {row0 + 1}, {Say(step)}: row {row + 1} between rows {p + 1} and {q + 1}");
                    T.True(!moved || movedP || movedQ, $"{text} in row {row0 + 1}, {Say(step)}: row {row + 1} reads other cells, and the ends of its piece do not say so");
                }
            }
        }
        T.Note($"{stretches} formulas filled down: {pieces} pieces, {rowsChecked} rows inside them compared; {apart} pieces ({rowsApart} rows) where each row has its own formula, and {wholeRows} more where a range became whole rows.");
        T.True(pieces > 2 * stretches && apart > 50 && rowsChecked > 20000, "too few pieces");

        static int Whole(string text)
        {
            int n = 0;
            var reader = new ReferenceReader(text);
            while (reader.Next(out var found)) if (found.Ref.Shape == RefShape.Rows) n++;
            return n;
        }
    }

    // ---- the parser ----

    static void SameAsParser()
    {
        var book = new Workbook();
        var sheet1 = book.AddSheet("Sheet1");
        var data = book.AddSheet("Data");
        book.AddSheet("My Sheet");
        var make = new Maker(4);
        var formulas = new List<string>();
        for (int round = 0; round < 3000; round++)
        {
            var step = make.Change("Sheet1", id: round % 3 + 1);
            var (rows, cols) = Around(step);
            string text = make.Formula(rows, cols);
            formulas.Add(text);
            // With what a change leaves to remember, and what a second change makes of that.
            string after = Kept(text, round % 2 == 0, step);
            formulas.Add(after);
            formulas.Add(Kept(after, round % 2 == 0, make.Change("Sheet1", id: 4)));
        }
        // And the formulas of the other reference files: few references, but everything else a formula may hold.
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "excel-edges.txt")))
        {
            string[] parts = line.Split('\t');
            if (parts.Length >= 3 && char.IsAsciiDigit(parts[0][0])) formulas.Add(parts[1]);
        }
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "reference-structure.txt")))
        {
            string[] parts = line.Split('\t');
            if (parts[0] == "f") { formulas.Add(parts[1]); formulas.Add(parts[2]); formulas.Add(parts[3]); }
        }

        const int row = 10, col = 5;
        int read = 0, references = 0, notRead = 0;
        foreach (string text in formulas)
        {
            foreach (var home in new[] { sheet1, data })
            {
                var parser = new Parser(book, home, row, col);
                parser.ParseFormula(text);
                if (parser.Failed) { notRead++; continue; }
                var byParser = new HashSet<(Sheet, int, bool, int, bool, int, bool, int, bool)>();
                foreach (var t in parser.Refs)
                {
                    int r0 = t.Row0Fixed ? t.Row0 : row + t.Row0, r1 = t.Row1Fixed ? t.Row1 : row + t.Row1;
                    int c0 = t.Col0Fixed ? t.Col0 : col + t.Col0, c1 = t.Col1Fixed ? t.Col1 : col + t.Col1;
                    bool r0Held = t.Row0Fixed, r1Held = t.Row1Fixed, c0Held = t.Col0Fixed, c1Held = t.Col1Fixed;
                    if (r1 < r0) { (r0, r1) = (r1, r0); (r0Held, r1Held) = (r1Held, r0Held); }
                    if (c1 < c0) { (c0, c1) = (c1, c0); (c0Held, c1Held) = (c1Held, c0Held); }
                    byParser.Add((t.OnSheet ?? home, r0, r0Held, r1, r1Held, c0, c0Held, c1, c1Held));
                }
                var byReader = new HashSet<(Sheet, int, bool, int, bool, int, bool, int, bool)>();
                var reader = new ReferenceReader(text);
                while (reader.Next(out var found))
                {
                    if (found.IsMemo && found.MemoKind == Memo.Dead) continue;
                    var r = found.Ref;
                    Sheet? on = home;
                    if (r.HasSheet)
                    {
                        string name = text.Substring(r.SheetStart, r.SheetLength);
                        if (r.SheetQuoted) name = name[1..^1].Replace("''", "'");
                        on = book.FindSheet(name);
                        if (on == null) continue;
                    }
                    // The parser holds whole columns and whole rows fast, with or without dollar signs.
                    bool whole = r.Shape is RefShape.Columns or RefShape.Rows;
                    byReader.Add((on, r.RowLo.At, whole || r.RowLo.Held, r.RowHi.At, whole || r.RowHi.Held, r.ColLo.At, whole || r.ColLo.Held, r.ColHi.At, whole || r.ColHi.Held));
                }
                read++;
                references += byParser.Count;
                if (!byParser.SetEquals(byReader))
                    throw new Failed($"{StructureText.Shown(text)} on {home.Name}: the parser reads {byParser.Count} references, the rewriting finds {byReader.Count}: " +
                        string.Join(" ", byParser.Except(byReader).Select(x => "parser only " + Say(x))) + " " + string.Join(" ", byReader.Except(byParser).Select(x => "rewriting only " + Say(x))));
                T.Checks++;
            }
        }
        T.Note($"{read} formulas read, {references} references in them; {notRead} that the parser does not read were left out.");
        T.True(read > 20000 && references > 30000, "too few formulas");

        static string Say((Sheet Sheet, int R0, bool R0Held, int R1, bool R1Held, int C0, bool C0Held, int C1, bool C1Held) x) =>
            $"{x.Sheet.Name}!{(x.C0Held ? "$" : "")}{Letters(x.C0)}{(x.R0Held ? "$" : "")}{x.R0 + 1}:{(x.C1Held ? "$" : "")}{Letters(x.C1)}{(x.R1Held ? "$" : "")}{x.R1 + 1}";
    }

    static void ParserReads()
    {
        var book = new Workbook();
        var sheet = book.AddSheet("Sheet1");
        book.AddSheet("Data");

        (bool Failed, int Refs) Parse(string text)
        {
            var parser = new Parser(book, sheet, 0, 0);
            parser.ParseFormula(text);
            return (parser.Failed, parser.Refs.Count);
        }

        // A lost reference reads #REF! and names no cell; of a reference cut short, what is left is read.
        string lost = Kept("A5+B1", true, RowsOut(4, 2, id: 7));
        T.Same(Parse(lost), (false, 1), "a formula with a lost reference");
        string cut = Kept("SUM(a5:a8)+B1", true, RowsOut(4, 2, id: 7));
        T.Same(Parse(cut), (false, 2), "a formula with a reference cut short");
        string both = Kept(cut, true, RowsOut(4, 2, id: 8));
        T.Same(Parse(both), (false, 1), "a formula with a reference cut short and then lost");
        string spill = Kept("SUM(A5#)", true, RowsOut(4, 2, id: 7));
        T.Same(Parse(spill), (false, 0), "a lost reference to a spilled range");
        // As other programs write lost references.
        foreach (string text in new[] { "#REF!A5+1", "SUM(#REF!A1:A6)", "SUM(#REF!5:6)+#REF!$A:$B", "#REF!#REF!+1", "#REF!#", "Data!#REF!+1", "SUM(Data!#REF!#)", "SUM(_xlfn.ANCHORARRAY(#REF!A5))", "_xlfn.ANCHORARRAY(#REF!)+1", "SUM(_xlfn.ANCHORARRAY(Data!#REF!))", "Gone!A5+1", "IF(TRUE,#REF!,A5:A6)" })
            T.True(!Parse(text).Failed, text + " is read");
        T.Same(Parse("IF(TRUE,#REF!,A5:A6)").Refs, 1, "a reference after #REF! and a comma is a reference");
        T.Same(Parse("#REF!A5+1").Refs, 0, "the cells of a deleted worksheet are no reference");

        // In a workbook: the formula shows #REF!, and its text is read back without the marks.
        var b = new Book();
        b.Set("A1", 2).Set("A2", 3);
        b.F("B1", "A1+A2");
        b.Calc();
        b.Number("B1", 5);
        // The marks typed from outside are made harmless where a formula is read, and stay text inside quotation marks.
        b.F("B2", "\"a" + Memo.Open + "D1" + Memo.Break + "b\"&A1");
        b.F("B3", Memo.Open + "D1" + Memo.Break + "A1" + Memo.Close + "+1");
        b.Calc();
        b.Text("B2", "a" + Memo.Open + "D1" + Memo.Break + "b2");
        T.True(!Memo.In(b.S.GetFormula(2, 1)!), "marks from outside do not get into a formula");
    }
}
