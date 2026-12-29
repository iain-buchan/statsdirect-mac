using System.Buffers;
using System.Text;
using System.Text.Json;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// What a user types, as a file holds it (FormulaEntry), and what the page checks it by. The page's own tests
/// (Grid/formula-entry.test.mjs) go through the same two files, entry-cases.txt and entry-refused.txt: one list of
/// decisions for both sides, since a formula that the page takes and the writer refuses could not be saved, and one that
/// Excel does not take would make the whole workbook damaged to it.
/// </summary>
internal static class EntryTests
{
    static readonly string[] recorded = ["excel-lists.txt", "excel-edges.txt", "excel-nested.txt", "excel-everyday.txt", "excel-subtotal.txt"];

    public static void All()
    {
        T.Run("the table of functions that the page checks typed formulas by", Table);
        T.Run("typed formulas as a file holds them", Cases);
        T.Run("how long a typed formula and its parts may be", Limits);
        T.Run("every formula that Excel took may be typed, and none that it refuses", Recorded);
    }

    /// <summary>FORMULA_TEST_TYPED: what becomes of each line of a file. Names stand first: name, a tab, the name, a tab, what it refers to.</summary>
    public static int Write(string path)
    {
        var lines = File.ReadAllLines(path);
        var names = Names(lines).ToList();
        var entry = new FormulaEntry(["S1", "T2", "O'Neil's 2", "My sheet", "Sheet1", "Étude"], names);
        File.WriteAllLines(path + ".out", lines.Skip(names.Count).Select(line => (entry.ToFile(line, "S1", false) ?? "-") + "\t" + (entry.ToFile(line, "S1", true) ?? "-")), new UTF8Encoding(false));
        return 0;
    }

    static string[] Lines(string name) => File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, name));

    static IEnumerable<(string, string, string?)> Names(IEnumerable<string> lines) =>
        lines.Where(line => line.StartsWith("name\t", StringComparison.Ordinal)).Select(line => line.Split('\t')).Select(p => (p[1], p[2], p.Length > 3 ? p[3] : null));

    static void Table() =>
        T.Same(string.Join('\n', Lines("formula-functions.json").Except(FunctionTable.PageTable().Split('\n')).Take(5)), "",
            "lines of Grid/formula-functions.json that are not the engine's; FORMULA_TEST_TABLE writes the file anew");

    static void Cases()
    {
        string[] lines = Lines("entry-cases.txt");
        var entry = new FormulaEntry(lines.Where(l => l.StartsWith("sheet\t", StringComparison.Ordinal)).Select(l => l[6..]), Names(lines));
        int cases = 0;
        foreach (string line in lines)
        {
            string[] p = line.Split('\t');
            bool dynamic = p[0] == "d";
            switch (p[0])
            {
                case "o" or "d":
                    T.Same(entry.ToFile(p[1], "S1", dynamic) ?? "refused", p[2], "what a file holds of =" + p[1]);
                    T.True(entry.Reads(p[2], "S1", dynamic), "the engine reads that of =" + p[1]);
                    break;
                case "no":
                    T.Same(entry.ToFile(p[1], "S1", false) ?? entry.ToFile(p[1], "S1", true) ?? "refused", "refused", "what becomes of =" + p[1]);
                    break;
                case "shown" when p[2].Length > 0:
                    // An older formula that is shown for editing and entered as it is shown stays what it was.
                    T.Same(entry.ToFile(p[2], "S1", false) ?? "refused", p[1], "what a file holds of =" + p[2]);
                    break;
                case "known":
                    T.Same(Told(entry), p[1], "what the page is told of the names");
                    break;
                default: continue;
            }
            cases++;
        }
        T.True(cases > 150, "cases in the file");
    }

    /// <summary>What the session tells the page of a workbook's names, in the order of the list.</summary>
    static string Told(FormulaEntry entry)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            FormulaEntry.WriteNames(writer, entry.Book);
            writer.WriteEndObject();
        }
        string text = Encoding.UTF8.GetString(buffer.WrittenSpan);
        return text == "{}" ? "" : text["{\"names\":".Length..^1];
    }

    // The file gets quotation marks round the name of a worksheet that could be read as a cell, as Excel writes it.
    static string Plain(string formula) => System.Text.RegularExpressions.Regex.Replace(formula, "'(S1|V1|E1|T2)'!", "$1!");

    static string WithoutMarks(string file) => file.Replace("_xlfn.", "").Replace("_xlws.", "").Replace("_xlpm.", "").Replace("_xleta.", "");

    static void Limits()
    {
        // A worksheet may be named like a mark of Excel's: the file gets it in quotation marks. Before a function or a name, a mark is not typed.
        var named = new FormulaEntry(["S1", "_xlfn.Data", "_xlpm.x"]);
        foreach (var (typed, file) in new[]
        {
            ("_xlfn.Data!A1+3", "'_xlfn.Data'!A1+3"), ("SUM(_XLFN.data!A1#)", "SUM(_xlfn.ANCHORARRAY('_XLFN.data'!A1))"), ("@_xlpm.x!A1:A3", "'_xlpm.x'!A1:A3"),
            ("_xlfn.Data!A1+S1!A1", "'_xlfn.Data'!A1+'S1'!A1"), ("STDEV.S('_xlfn.Data'!A1:A3,_xlpm.x!A1)", "_xlfn.STDEV.S('_xlfn.Data'!A1:A3,'_xlpm.x'!A1)"), ("_xlfn.STDEV.S(A1:A3)", "refused"), ("LET(_xlpm.x,1,_xlpm.x)", "refused"),
        }) T.Same(named.ToFile(typed, "S1", false) ?? named.ToFile(typed, "S1", true) ?? "refused", file, "what a file holds of =" + typed);
        // A worksheet's name goes into a file as a change of the name would write it there, however it is typed.
        foreach (string name in new[] { "TRUE", "false", "Q1", "RC", "R1C1", "c", "ABC123", "Data.1", "Année", "_a", "Data", "Results_2", "ABCD1", "x", "R2D2", "a\\b" })
        {
            var one = new FormulaEntry(["S1", name]);
            string wanted = StructureText.BeforeMark(name) + "!A1";
            T.Same(one.ToFile(name + "!A1", "S1", false), wanted, "what a file holds of =" + name + "!A1");
            T.Same(one.ToFile(StructureText.Quoted(name) + "!A1", "S1", false), StructureText.Quoted(name) + "!A1", "and in quotation marks");
            T.Same(StructureText.Renamed("Old!A1", "Old", name), wanted, "after a change of the worksheet's name to " + name);
        }
        var entry = new FormulaEntry(["S1", "TRUE"]);
        void Taken(string typed, bool taken, string what) => T.Same(entry.ToFile(typed, "S1", false) != null, taken, what);
        Taken("", false, "nothing");
        Taken(" ", false, "a space");
        Taken("=1", false, "a second =");
        Taken("A1\u00a0", false, "a no-break space at the end");
        Taken("A1 +\t1", false, "a tab");
        Taken("A1\n+1", false, "a line break");
        Taken("SUM(1,\u200e2)", false, "a mark that does not show");
        Taken("\"\ud800\"", false, "half of a letter");
        Taken("\"😀\"&\"µ\"", true, "an emoji in quotation marks");
        Taken("\"" + new string('x', 255) + "\"", true, "a text of 255 characters");
        Taken("\"" + new string('x', 256) + "\"", false, "a text of 256 characters");
        Taken("A1" + new string(' ', 8189), true, "8,191 characters");
        Taken("A1" + new string(' ', 8190), false, "8,192 characters");
        Taken("STDEV.S(A1:A5" + new string(' ', 8191 - 6 - 14) + ")", true, "8,191 characters with the mark a file puts before the function");
        Taken("STDEV.S(A1:A5" + new string(' ', 8191 - 5 - 14) + ")", false, "8,192 with that mark");
        Taken("TRUE!A1" + new string(' ', 8191 - 2 - 7), true, "8,191 characters with the quotation marks round a worksheet's name");
        Taken("TRUE!A1" + new string(' ', 8191 - 1 - 7), false, "8,192 with them");
        Taken(string.Concat(Enumerable.Repeat("ABS(", 64)) + "1" + new string(')', 64), true, "64 functions one inside the other");
        Taken(string.Concat(Enumerable.Repeat("ABS(", 66)) + "1" + new string(')', 66), false, "66 functions one inside the other");
        Taken("SUM(" + string.Join(',', Enumerable.Repeat("A1", 255)) + ")", true, "255 arguments");
        Taken("SUM(" + string.Join(',', Enumerable.Repeat("A1", 256)) + ")", false, "256 arguments");
        // (Excel took a sum of 2,040 cells and not one of 2,100: it holds 16,384 bytes of a formula.)
        Taken(string.Join('+', Enumerable.Repeat("A1", 1990)), true, "a sum of 1,990 cells");
        Taken(string.Join('+', Enumerable.Repeat("A1", 2100)), false, "a sum of 2,100 cells");
    }

    /// <summary>
    /// The formulas of which Excel's answers are recorded, each typed as it stands there: a file then holds the same but
    /// for the marks before names. entry-refused.txt has the few that are not entered here (x), and the ones that Excel
    /// refuses (r). (Excel for Mac 16.118, December 2026.)
    /// </summary>
    static void Recorded()
    {
        var formulas = new HashSet<string>();
        var names = new List<(string, string, string?)>();
        foreach (string file in recorded)
        {
            string[] lines = Lines(file);
            foreach (var name in Names(lines))
                if (!names.Exists(n => n.Item1 == name.Item1)) names.Add(name);
            foreach (string line in lines)
            {
                string[] p = line.Split('\t');
                if (p.Length > 2 && p[0].Length > 0 && (p[0] == "-" || p[0].All(char.IsAsciiDigit))) formulas.Add(WithoutMarks(p[1]));
            }
        }
        var entry = new FormulaEntry(["S1", "V1", "E1", "T2"], names);
        var left = new HashSet<string>();
        int refused = 0;
        foreach (string line in Lines("entry-refused.txt"))
        {
            if (line.StartsWith("x\t", StringComparison.Ordinal)) left.Add(line[2..]);
            else if (line.StartsWith("known\t", StringComparison.Ordinal)) T.Same(Told(entry), line[6..], "what the page is told of the names");
            else if (line.StartsWith("r\t", StringComparison.Ordinal))
            {
                refused++;
                if ((entry.ToFile(line[2..], "S1", false) ?? entry.ToFile(line[2..], "S1", true)) is { } file) T.Same(file, "refused", "a formula Excel refuses, =" + line[2..]);
            }
        }
        T.Same(refused, 2427, "formulas that Excel refuses");
        int taken = 0;
        foreach (string typed in formulas)
        {
            string? file = entry.ToFile(typed, "S1", true), older = entry.ToFile(typed, "S1", false);
            if (left.Contains(typed) || file == null || older == null)
            {
                if (!left.Contains(typed) || file != null || older != null) T.Same(file ?? "refused", left.Contains(typed) ? "refused" : "taken", "=" + typed);
                continue;
            }
            taken++;
            if (!entry.Reads(file, "S1", true) || !entry.Reads(older, "S1", false)) T.Same("not read", "read", file);
            string without = WithoutMarks(file);
            if (without != typed && !typed.Contains('@') && !typed.Contains('#')) T.Same(Plain(without), Plain(typed), "what a file holds, without its marks");
        }
        T.Same(taken + left.Count, formulas.Count, "formulas compared");
        T.Note($"{taken} formulas that Excel took are taken here, {left.Count} are not entered here on purpose; {refused} that it refuses are refused.");
    }
}
