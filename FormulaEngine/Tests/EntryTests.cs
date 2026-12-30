using System.Text.RegularExpressions;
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
        T.Run("a formula with @ gives from the file what it gave where it was typed", Meaning);
        T.Run("a file holds the @ that Excel's file holds", Signs);
        T.Run("the IRR of several ranges at once is found in a formula of a file", SeveralRates);
        T.Run("the IRR of a range that a cell has turned into several is found as well", RatesAsCellsStand);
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

    static void Table()
    {
        string[] page = Lines("formula-functions.json"), own = PageTable().Split('\n');
        T.Same(string.Join('\n', page.Except(own).Concat(own.Except(page).Where(line => line.Length > 0)).Take(5)), "",
            "lines of Grid/formula-functions.json that are not the engine's; FORMULA_TEST_TABLE writes the file anew");
    }

    /// <summary>
    /// excel-at.txt: a range where a function wants one value, typed with an @, with the text of Excel's own file. (The page leaves out an @ that
    /// Excel shows there by itself before the formula comes here: Tests/formula-entries.mjs.)
    /// </summary>
    static void Signs()
    {
        var other = new List<string>();
        int typed = 0;
        foreach (string line in Lines("excel-at.txt"))
        {
            string[] p = line.Split('\t');
            if (p[0] != "typed" || atSigns.ToFile(p[1], "S1", p[3] == "array") is not { } file) continue;
            typed++;
            // (An @ before the pattern of days off, beside a list of holidays, stays here. It says nothing that the formula would not.)
            if (file != p[4] && !Regex.IsMatch(p[1], @"^(?:NETWORKDAYS|WORKDAY)\.INTL\(.*\{")) other.Add($"={p[1]}: {file}, in Excel {p[4]}");
        }
        T.True(typed > 1400, $"{typed} formulas typed with @ were compared");
        T.Same(string.Join("; ", other.Take(8)), "", $"{other.Count} formulas that a file holds otherwise than Excel's");
    }
    static readonly FormulaEntry atSigns = new(["S1"], []);

    static readonly HashSet<string> inTurn = ["AVERAGEIFS", "COUNTIFS", "IFS", "MAXIFS", "MINIFS", "SORTBY", "SUMIFS", "SWITCH"];

    /// <summary>
    /// The table that the page checks typed formulas by: the engine's, and for each function what excel-places.txt says of it, as one text. Its
    /// first letter is what the function gives (1 one value, l list, m several, w worked, r range, o open, x by its own rule), then two letters stand for
    /// each argument, without those at the end that repeat the last ones.
    /// </summary>
    internal static string PageTable()
    {
        var places = new Dictionary<string, string>();
        foreach (string line in Lines("excel-places.txt"))
        {
            string[] p = line.Split('\t');
            if (p.Length < 2 || line[0] == '#') continue;
            var letters = p.Length > 2 ? p[2].Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList() : [];
            if (!inTurn.Contains(p[0])) while (letters.Count > 1 && letters[^1] == letters[^2]) letters.RemoveAt(letters.Count - 1);
            places.Add(p[0], p[1] switch { "one" => "1", "list" => "l", "several" => "m", "worked" => "w", "range" => "r", "open" => "o", "own" => "x", _ => throw new InvalidDataException(line) } + string.Concat(letters));
        }
        return string.Join('\n', FunctionTable.PageTable().Split('\n').Select(line => line.IndexOf("\":[", StringComparison.Ordinal) is > 0 and var end ? line.Insert(line.LastIndexOf(']'), $",\"{places[line[1..end]]}\"") : line));
    }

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
                    // An older formula that is shown for editing and entered as it is shown stays what it was, but for the
                    // cells of a deleted worksheet: a file holds #REF! alone for them. (The page takes away each @ that Excel
                    // shows by itself, with the brackets that Excel puts round what it stands before.)
                    T.True(entry.Reads(p[1], "S1", false), "the engine reads =" + p[1]);
                    if (p[2].Contains("@(")) break;
                    T.Same(entry.ToFile(p[2].Replace("@", ""), "S1", false) ?? "refused", Regex.Replace(p[1], @"#REF![$\w]+(:[$\w]+)?", "#REF!"), "what a file holds of =" + p[2]);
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

    // What the text does not tell the calculation does: INDEX(B1:B2,C1) is one cell, and both once C1 is 0 or empty (Workbook.RatesOfSeveral).
    static void RatesAsCellsStand()
    {
        const string many = "INDEX(B1:B2,C1)", ranges = "OFFSET(A1,0,0," + many + ")";
        string[] changing = ["IRR(" + ranges + ")", "SUM(IRR(" + ranges + "),1)", "IFERROR(IRR(" + ranges + "),7)", "IF(ISERROR(IRR(" + ranges + ")),1,2)", "IRR(INDIRECT(INDEX(D1:D2,C1)))", "IRR(" + ranges + ",0.1)",
            "IRR(IF(TRUE," + ranges + "))", "LET(r," + ranges + ",IRR(r))", "LET(r," + ranges + ",IRR(r)+SUM(r))", "LET(r," + ranges + ",SUM(r)+IRR(r))", "LET(k," + many + ",IRR(OFFSET(A1,0,0,k)))",
            "LAMBDA(k,IRR(OFFSET(A1,0,0,k)))(" + many + ")", "SUM(" + ranges + ")+IRR(" + ranges + ")", "IRR(Used)", "Whole", "1/Whole", "Of(" + many + ")", "MAX(MAP(C1,LAMBDA(c,IRR(OFFSET(A1,0,0,INDEX(B1:B2,c))))))",
            "REDUCE(0,C1,LAMBDA(a,c,a+IRR(OFFSET(A1,0,0,INDEX(B1:B2,c)))))", "IRR(OFFSET(A1,0,0,OFFSET(B1,0,0,2-C1)))"];
        string[] never = ["NPV(0.1," + ranges + ")", "SUM(" + ranges + ")", "SUM(" + ranges + ")+IRR(A1:A3)", "LET(r," + ranges + ",SUM(r)+IRR(A1:A3))", "MAP(B1:B2,LAMBDA(k,IRR(OFFSET(A1,0,0,k))))",
            "IRR(A1:A3," + many + "/10)", "IRR(INDEX(A1:B3,0,C1+1))", "IRR(OFFSET(A1,C1*0,0,3))", "XIRR(A1:A3," + ranges + ")", "MIRR(" + ranges + ",0.1,0.1)"];
        static Book With(string formula, FormulaKind kind)
        {
            var b = new Book().Set("A1", -100).Set("A2", 60).Set("A3", 90).Set("B1", 3).Set("B2", 2).Set("C1", 1).Set("D1", "A1:A3").Set("D2", "A1:A2");
            b.W.DefineName("Used", "OFFSET(Sheet1!$A$1,0,0,INDEX(Sheet1!$B$1:$B$2,Sheet1!$C$1))");
            b.W.DefineName("Whole", "IRR(OFFSET(Sheet1!$A$1,0,0,INDEX(Sheet1!$B$1:$B$2,Sheet1!$C$1)))");
            b.W.DefineName("Of", "LAMBDA(k,IRR(OFFSET(Sheet1!$A$1,0,0,k)))");
            if (kind == FormulaKind.Fixed) b.S.SetFormula(0, 6, "=" + formula, kind, 1, 1); else b.S.SetFormula(0, 6, "=" + formula, kind);
            b.Calc();
            return b;
        }
        foreach (var kind in new[] { FormulaKind.Dynamic, FormulaKind.Fixed })
            foreach (string formula in (string[])[.. changing, .. never])
            {
                bool may = Array.IndexOf(changing, formula) >= 0;
                var b = With(formula, kind);
                T.Same(Told(b), null, $"={formula} ({kind}) with 1 in C1");
                b.Set("C1", 0); b.Calc();
                T.Same(Told(b), may ? "Sheet1!G1" : null, $"={formula} ({kind}) with 0 in C1");
                b.Clear("C1"); b.Calc();
                T.Same(Told(b), may ? "Sheet1!G1" : null, $"={formula} ({kind}) with nothing in C1");
                b.Set("C1", 2); b.Calc();
                T.Same(Told(b), null, $"={formula} ({kind}) with 2 in C1");
            }
        // Where the cells are by now, the first of them, and none that is gone.
        var c = With(changing[0], FormulaKind.Dynamic);
        c.S.SetFormula(4, 5, "=" + changing[1], FormulaKind.Dynamic); c.Set("C1", 0); c.Calc();
        T.Same(Told(c), "Sheet1!G1", "the first of two");
        c.W.InsertRows(c.S, 0, 2); c.Calc(); T.Same(Told(c), "Sheet1!G3", "after two new rows");
        c.W.RenameSheet(c.S, "Rates"); c.Calc(); T.Same(Told(c), "Rates!G3", "after another name");
        c.Clear("G3"); c.Calc(); T.Same(Told(c), "Rates!F7", "after the first was cleared");
        c.S.SetFormula(6, 5, "=IRR(A3:A5)", FormulaKind.Dynamic); c.Calc(); T.Same(Told(c), null, "after the other was typed over");
    }
    static string? Told(Book b) => b.W.FirstRateOfSeveral() is { } at ? $"{at.Sheet.Name}!{(char)('A' + at.Col)}{at.Row + 1}" : null;

    /// <summary>
    /// Excel for Mac 16.118 closes when it works out =SUM(IRR(OFFSET(A1:A9,{0,1},0))). The page does not take such a formula (Grid/formula-entry.test.mjs
    /// asks it for the same ones), and a save names the cell of one that the file brought (FullEngine/WorkbookTabs.cs).
    /// </summary>
    static void SeveralRates()
    {
        (string, string, string?)[] names = [("Payments", "Data!$A$1:$A$9", null), ("Several", "OFFSET(Data!$A$1:$A$3,{0,1},0)", null), ("Again", "Several", null),
            ("Both", "IRR(OFFSET(Data!$A$1:$A$3,0,{0,1}))", null), ("Moved", "LAMBDA(k,IRR(OFFSET(Data!$A$1:$A$3,k,0)))", null), ("Same", "Moved", null),
            ("Used", "OFFSET(Data!$A$1,0,0,INDEX(Data!$B:$B,Data!$C$1))", null)];
        var entry = new FormulaEntry(["Data", "More"], names);
        string[] several = ["OFFSET(A1:A3,{0,1},0)", "OFFSET(A1,0,0,A1:A3,1)", "OFFSET(A1:A3,ROW(A1:A2)-1,0)", "OFFSET(A1:A3,-{0,1},0)", "OFFSET(A1:A3,INT({0,1}),0)", "OFFSET(A1:A3,_xlfn.SEQUENCE(2),0)",
            "OFFSET(A1:A3,TRANSPOSE(B1:B3),0)", "OFFSET(A1:A3,_xlfn.ANCHORARRAY(B1),0)", "INDIRECT({\"A1:A3\",\"B1:B3\"})", "INDIRECT(\"A\"&ROW(1:3))", "IF(TRUE,OFFSET(A1:A3,{0,1},0))",
            "CHOOSE(2,A1:A3,OFFSET(A1:A3,{0,1},0))", "OFFSET(OFFSET(A1:A3,{0,1},0),0,0)", "_xlfn.LET(_xlpm.k,{0,1},OFFSET(A1:A3,_xlpm.k,0))", "Several", "Again", "IF(TRUE,Several)"];
        foreach (var given in several)
            foreach (var formula in new[] { $"IRR({given})", $"IRR({given},0.1)", $"SUM(IRR({given}))", $"IF(A1>0,IRR({given}),0)", $"_xlfn.LET(_xlpm.p,{given},IRR(_xlpm.p))" })
                T.True(entry.SeveralRates(formula, "Data"), "=" + formula + " is one");
        foreach (var formula in new[] { "Both", "SUM(Both)+1", "Moved({0,1})", "Same({0,1})", "Moved(A1:A2)", "_xlfn.LET(_xlpm.f,Moved,_xlpm.f({0,1}))", "_xlfn.LAMBDA(_xlpm.k,Moved(_xlpm.k))({0,1})",
            "_xlfn.LAMBDA(_xlpm.k,IRR(OFFSET(A1:A3,_xlpm.k,0)))({0,1})", "_xlfn.LAMBDA(_xlpm.k,_xlfn.LAMBDA(_xlpm.j,IRR(OFFSET(A1:A3,_xlpm.k+_xlpm.j,0)))(1))({0,1})", "_xlfn.BYROW(A1:B2,Moved)",
            "_xlfn.BYROW({1,2},Moved)", "_xlfn.BYCOL(A1:B2,_xlfn.LET(_xlpm.f,Moved,_xlpm.f))", "_xlfn.BYROW(A1:B2,_xlfn.LAMBDA(_xlpm.r,IRR(OFFSET(A1:A3,_xlpm.r,0))))",
            "_xlfn.REDUCE({0,1},A1:A2,_xlfn.LAMBDA(_xlpm.a,_xlpm.v,IRR(OFFSET(A1:A3,_xlpm.a,0))))", "_xlfn.SCAN(A1:A2,A1:A2,Moved)" })
            T.True(entry.SeveralRates(formula, "More"), "=" + formula + " is one");
        foreach (var formula in new[] { "IRR(A1:A9)", "IRR(Payments)", "IRR(Used)", "IRR(OFFSET(A1,0,0,B1))", "IRR(OFFSET(A1,0,0,COUNT(A:A),1))", "IRR(OFFSET(A1,0,0,INDEX(B:B,C1)))",
            "IRR(OFFSET(A1,0,0,VLOOKUP(3,B1:C9,2,0)))", "IRR(OFFSET(A1,MAX(ROW(A1:A3)),0,5))", "IRR(OFFSET(A1:A3,_xlfn.SINGLE(B1:B3),0))", "IRR(INDIRECT(\"A1:A\"&B1))", "IRR(IF(B1=1,A1:A5,C1:C5))",
            "NPV(IRR(A1:A3),OFFSET(A1:A3,{0,1},0))", "SUMPRODUCT(SUBTOTAL(9,Several))", "Moved(1)", "Same(SUM({0,1}))", "Moved(B1)+Moved(B2)", "_xlfn.LAMBDA(_xlpm.k,Moved(_xlpm.k))(1)",
            "_xlfn.MAP({0,1},Moved)", "_xlfn.MAP({0,1},_xlfn.LAMBDA(_xlpm.k,Moved(_xlpm.k)))", "_xlfn.BYROW(A1:A2,Moved)", "_xlfn.BYCOL(A1:B1,Moved)", "_xlfn.BYROW(A1:B2,_xlfn.LAMBDA(_xlpm.r,Moved(SUM(_xlpm.r))))",
            "_xlfn.REDUCE(0,{0,1},_xlfn.LAMBDA(_xlpm.a,_xlpm.v,_xlpm.a+IRR(OFFSET(A1:A3,_xlpm.v,0))))", "_xlfn.SCAN(0,{0,1},_xlfn.LAMBDA(_xlpm.a,_xlpm.v,_xlpm.a+Moved(_xlpm.v)))", "Moved", "1+", "" })
            T.True(!entry.SeveralRates(formula, "Data"), "=" + formula + " is none");
        string told = Told(entry);
        foreach (var (name, says) in new[] { ("Payments", ""), ("Several", "ranges"), ("Again", "ranges"), ("Both", "rates"), ("Moved", "ratesOf"), ("Same", "ratesOf"), ("Used", "") })
        {
            string mine = Regex.Match(told, "\\{\"name\":\"" + name + "\"[^}]*\\}").Value;
            T.True(mine.Length > 0, name + " is told of");
            foreach (var word in new[] { "ranges", "rates", "ratesOf" })
                T.Same(mine.Contains($"\"{word}\":true"), word == says, $"{name}: {word}");
        }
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

    // Ranges by themselves, by names and from functions, what is an array, and what is one value: each stands after an @.
    static readonly string[] single = ["A1:A6", "$A:$A", "2:2", "A1", "Rng", "Twice", "One", "Lst", "A1:B1", "(A1:A6)", "(A1:A6*2)", "OFFSET(A1,0,0,6)", "OFFSET(A1,1,0)", "INDIRECT(\"A1:A6\")", "INDEX(A1:B6,0,1)",
        "INDEX(A1:B6,2,0)", "INDEX(A1:A6,3)", "INDEX(Rng,0)", "INDEX(IFS(TRUE,A1:B6),0,1)", "INDEX(IF(TRUE,A1:B6),0,1)", "INDEX(A1:A6,{1;3})", "IF(TRUE,A1:A6)", "IF(TRUE,A1:A6,B1:B6)", "IF(A1:A6>2,1,0)", "IF(A2:A3>0,A1:A6)",
        "IF({TRUE,FALSE},A1:A6,B1:B6)", "IF(A1:A6,A1:A6,B1:B6)", "(IF({FALSE,TRUE},A1:A6,B1:B6))", "IF(TRUE,IF({TRUE,FALSE},A1:A6,B1:B6),7)", "IFS(TRUE,IF({TRUE,FALSE},A1:A6,B1:B6))", "SWITCH(1,1,CHOOSE({2,1},A1:A6,B1:B6))", "IFERROR(IF({TRUE,FALSE},A1:A6,B1:B6),9)", "LET(x,1,IF({TRUE,FALSE},A1:A6,B1:B6))", "IF(TRUE,,A1:A6)",
        "IF(TRUE,IFS(TRUE,A1:A6))", "IF(TRUE,IF(TRUE,A1:A6),7)", "IF(TRUE,Rng)", "IF(TRUE,Twice)", "IF(FALSE,1,OFFSET(A1,0,0,6))", "CHOOSE(2,B1:B6,A1:A6)", "CHOOSE({1,2},A1:A6,B1:B6)", "CHOOSE(A2:A3,1,A1:A6,B1:B6)", "OFFSET(A1,{0;1},0)", "OFFSET(A1:A6,0,A1:A2)", "INDIRECT({\"A1:A6\";\"B1:B6\"})", "INDEX(A1:B6,0,{1,2})", "INDEX(A1:B6,A1:A2,1)", "VLOOKUP(3,A1:B6,{1,2},FALSE)", "VLOOKUP(A1:A6,A1:B6,2,FALSE)", "CHOOSE(1,IFS(TRUE,A1:A6))",
        "CHOOSE(2,7,A1:A6)", "IFS(TRUE,A1:A6)", "IFS(FALSE,1,TRUE,A1:A6)", "IFS(A1>2,1,TRUE,2)", "IFS(TRUE,IF(TRUE,A1:A6))", "IFS(TRUE,OFFSET(A1,0,0,6))", "IFS(A1:A6>2,1,TRUE,2)", "IFS(TRUE,Rng)", "SWITCH(1,1,A1:A6)", "SWITCH(A1:A6,1,2,3)",
        "SWITCH(1,2,5,A1:A6)", "IFERROR(A1:A6,9)", "IFERROR(1/0,A1:A6)", "IFNA(A1:A6,9)", "IFERROR(IFS(TRUE,A1:A6),9)", "XLOOKUP(3,A1:A6,A1:B6)", "XLOOKUP(3,A1:A6,B1:B6)", "TAKE(A1:A6,6)", "DROP(A1:A7,1)", "TRIMRANGE(A1:A9)", "LET(x,A1:A6,x)",
        "LET(x,A1:A6,IF(TRUE,x))", "LET(x,2,x)", "SEQUENCE(6)", "TRANSPOSE(A1:F1)", "SUM(A1:A6)", "ABS(A1:A6)", "ABS(A1)", "ROW(A1:A6)", "ROW()", "TREND(B1:B6,A1:A6)", "CELL(\"row\",A3)", "LAMBDA(x,x)(A1:A6)", "Same(A1:A6)", "REDUCE(0,A1:A6,LAMBDA(a,b,b))",
        "{3;4;5}", "@A1:A6", "SUM(@A1:A6,IFS(TRUE,A1:A6))"];

    // Where it stands: # is its place.
    static readonly string[] places = ["#", "(#)", "#+1", "1+#", "-#", "#%", "#&\"x\"", "#=3", "2^#", "#*A1:A6", "ABS(#)", "ROUND(#,1)", "LEN(#)", "MOD(#,2)", "TEXT(#,\"0.0\")", "IF(#>2,1,2)", "IF(TRUE,#,5)", "IF(#,1,2)", "IF(A1,#)", "IFERROR(#,991)",
        "IFERROR(1/0,#)", "IFERROR(#+1,991)", "IFNA(#,991)", "IFNA(NA(),#)", "IFS(TRUE,#)", "IFS(#>2,1,TRUE,2)", "SWITCH(1,1,#)", "SWITCH(#,3,4,5)", "CHOOSE(1,#)", "CHOOSE(#,1,2,3,4,5,6)", "SUM(#)", "SUM(#,1)", "SUM(#*2)", "SUM(IF(TRUE,#))", "SUMPRODUCT(#*2)",
        "SUMPRODUCT(IFERROR(#,1))", "MAX(#)", "AVERAGE(#,1)", "STDEV(#,1)", "COUNT(#)", "AND(#,TRUE)", "NOT(#)", "N(#)", "T(#)", "ISNUMBER(#)", "ISERROR(#)", "TYPE(#)", "INDEX(A1:A6,#)", "INDEX(#,1)", "MATCH(#,A1:A6,0)", "VLOOKUP(#,A1:B6,2,FALSE)",
        "XLOOKUP(#,A1:A6,B1:B6)", "COUNTIF(A1:A6,#)", "SUMIF(A1:A6,#)", "SUMIFS(B1:B6,A1:A6,#)", "LARGE(A1:A6,#)", "SMALL(#,1)", "PERCENTILE(A1:A6,#/10)", "OFFSET(A1,#,0)", "INDIRECT(\"A\"&#)", "ROWS(#)", "ROW(#)", "SUBTOTAL(9,#)", "SEQUENCE(#)", "TEXTJOIN(\",\",TRUE,#)",
        "CONCATENATE(#,1)", "DATE(2026,#,1)", "NPV(0.1,#)", "FORECAST(#,B1:B6,A1:A6)", "T.DIST(#,5,TRUE)", "REPT(\"a\",#)", "LET(x,#,x+1)", "LET(x,1,#)", "LET(x,1,IFERROR(#,x))", "LAMBDA(x,x+1)(#)", "MAP(A1:A3,LAMBDA(x,x+#))", "Same(#)", "MMULT(#,1)", "SORT(#)",
        "FILTER(A1:A6,A1:A6=#)", "TRANSPOSE(#)", "FREQUENCY(#,1)", "AGGREGATE(9,6,#)", "CELL(\"row\",#)", "IF({1,0},#,2)", "TEXTJOIN(#,TRUE,A1:A6)", "ISEVEN(#)", "ERFC(#)", "GCD(#,4)", "EDATE(#,1)", "SUM(MROUND(#,2))",
        "SUMPRODUCT(QUOTIENT(#,2))"];

    /// <summary>
    /// @ before what an ordinary formula reads one cell of goes into the file as nothing. So it may only where the formula means the
    /// same without it, whatever stands round it, and in whatever row.
    /// </summary>
    static void Meaning()
    {
        (string, string, string?)[] names = [("Rng", "S1!$A$1:$A$6", null), ("Twice", "S1!$A$1:$A$6*2", null), ("One", "S1!$A$3", null), ("Lst", "{4,5,6}", null), ("Same", "LAMBDA(x,x)", null)];
        var entry = new FormulaEntry(["S1"], names);
        var random = new Random(29122026);
        var typed = new List<string>();
        foreach (string place in places)
            foreach (string one in single) typed.Add(place.Replace("#", "@" + one));
        int more = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_MORE"), out int asked) && asked > 0 ? asked : 1;
        string Any(string[] list) => list[random.Next(list.Length)];
        for (int i = 0; i < 6000 * more; i++) typed.Add(Any(places).Replace("#", Any(places).Replace("#", (random.Next(4) == 0 ? "" : "@") + Any(single))));

        var wrong = new Dictionary<string, string>();
        int compared = 0, without = 0;
        foreach (bool dynamic in new[] { false, true })
            for (int from = 0; from < typed.Count; from += 500)
            {
                var pairs = typed.Skip(from).Take(500).Select(text => (Typed: text, File: entry.ToFile(text, "S1", dynamic))).Where(pair => pair.File != null).ToList();
                Workbook[] books = [new(), new()];
                foreach (var book in books)
                {
                    var sheet = book.AddSheet("S1");
                    sheet.SetHiddenRows([], false);
                    foreach (var (name, refersTo, _) in names) book.DefineName(name, refersTo);
                    double[] a = [3, 8, 1, 6, 2, 5, 4], b = [2, 7, 1, 8, 3, 9, 6];
                    for (int r = 0; r < a.Length; r++) { sheet.SetNumber(r, 0, a[r]); sheet.SetNumber(r, 1, b[r]); }
                }
                // In a row of the ranges and in one below them, each with room for an array.
                for (int i = 0; i < pairs.Count; i++)
                    foreach (int row in new[] { 1, 19 })
                    {
                        books[0].Sheets[0].SetFormula(row, 9 + 9 * i, pairs[i].Typed, dynamic ? FormulaKind.Dynamic : FormulaKind.Ordinary);
                        books[1].Sheets[0].SetFormula(row, 9 + 9 * i, pairs[i].File!, dynamic ? FormulaKind.Dynamic : FormulaKind.Ordinary);
                    }
                foreach (var book in books) book.Recalculate();
                for (int i = 0; i < pairs.Count; i++)
                {
                    if (!dynamic && pairs[i].File!.Split("SINGLE(").Length < pairs[i].Typed.Split('@').Length) without++;
                    for (int cell = 0; cell < 2 * 6 * 8; cell++)
                    {
                        int row = (cell < 48 ? 1 : 19) + cell % 48 / 8, col = 9 + 9 * i + cell % 8;
                        compared++;
                        Value one = books[0].Sheets[0].GetValue(row, col), other = books[1].Sheets[0].GetValue(row, col);
                        if (one.ToString() != other.ToString() || books[0].Sheets[0].IsUsable(row, col) != books[1].Sheets[0].IsUsable(row, col))
                            wrong.TryAdd((dynamic ? "dynamic, =" : "ordinary, =") + pairs[i].Typed, $"{one}, and from the file ={pairs[i].File}: {other}");
                    }
                }
            }
        if (Environment.GetEnvironmentVariable("MEANING_DIFFERENCES") is { Length: > 0 } to) File.WriteAllLines(to, wrong.Select(w => w.Key + "\t" + w.Value));
        T.Same(wrong.Count, 0, "formulas that mean something else in the file, the first: " + string.Join("; ", wrong.Take(3).Select(w => w.Key + " " + w.Value)));
        T.True(without > 2000 && compared > 100000, $"{without} of the formulas went into the file without an @, {compared} cells were compared");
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
