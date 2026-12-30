using System.Globalization;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// Random workbooks and random edits. After every edit the workbook that was recalculated bit by bit must equal a
/// workbook built afresh from the same cells and calculated from nothing; what the engine says it recalculated must
/// be all that changed; and a copy loaded as a file would be loaded, with the results as saved, must check clean.
/// </summary>
static class RandomTests
{
    const int Rows = 40;            // rows that hold data
    const int Deep = 60;            // ranges and the odd edit reach this far
    const int Inputs = 3;           // columns A to C: typed values
    const int FirstFormula = 3, LastFormula = 5;      // D to F: formulas with one answer
    static readonly int[] Lanes = [7, 10, 13];         // H, K, N: array formulas, each with a free column beside it
    const int Reader = 16;          // Q: formulas that read what the arrays fill
    const int Width = 18;
    static readonly string[] SheetNames = ["S1", "Other Data"];

    public static void All()
    {
        T.Run("random edits controls: chains and conditional cycles", Chains);
        // FORMULA_TEST_MORE=20 runs twenty times as many workbooks, for a longer search, and FORMULA_TEST_SKIP=1000 passes over the first thousand.
        int more = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_MORE"), out int asked) && asked > 0 ? asked : 1;
        T.RunLong("random edits: recalculation equals calculation from scratch", () => Run(seeds: 60 * more, steps: 250, loops: false));
        T.RunLong("random edits with formulas that may read themselves", () => Run(seeds: 30 * more, steps: 200, loops: true));
    }

    // A direct or named LAMBDA and LET can wait for every earlier cell in a chain.
    // Exercise both scheduling orders and change a branch without replacing its formula.
    static void Chains()
    {
        const int links = 256;
        foreach (bool reverse in new[] { false, true })
        {
            var b = new Book();
            var other = b.W.AddSheet("Other");
            b.W.DefineName("Forward", "LAMBDA(item,IFERROR(item+1,0))");
            for (int i = 0; i < links; i++)
            {
                int n = reverse ? links - i : 1 + i;
                string x = n == 1 ? "A1" : $"B{n - 1}";
                string body = (n % 3) switch
                {
                    0 => $"=LET(v,{x},Forward(v))",
                    1 => $"=LAMBDA(item,IF(item>0,item+1,0))({x})",
                    _ => $"=IFERROR({x}+1,0)",
                };
                b.F($"B{n}", body);
            }
            b.F("A1", "=IFERROR(Sheet1!B256+1,0)", other);
            foreach (int flag in new[] { 1, 7, 2 })
            {
                b.Set("A1", flag).Calc();
                for (int i = 1; i <= links; i++)
                    T.True(b.Usable($"B{i}") && b.V($"B{i}").Number == flag + i, "handed-on chain");
                T.True(b.Usable("A1", other) && b.V("A1", other).Number == flag + links + 1, "last cell");
            }
            b.F("A1", "=IF(C1=1,12,A1)");
            foreach (int flag in new[] { 1, 0, 1 })
            {
                b.Set("C1", flag).Calc();
                // A conservative circular refusal of an untaken branch is allowed. Never permit the loop.
                bool ready = b.Usable("A1");
                T.True(!ready || flag == 1 && b.V("A1").Number == 12, "guarded self");
                for (int i = 1; i <= links; i++)
                    T.True(b.Usable($"B{i}") == ready && (!ready || b.V($"B{i}").Number == 12 + i), "chain following the choice");
                T.True(b.Usable("A1", other) == ready && (!ready || b.V("A1", other).Number == 12 + links + 1), "end of chain");
            }
            b.Set("A1", 9).Calc();
            T.True(b.Usable("A1", other) && b.V("A1", other).Number == 9 + links + 1, "recovery");
        }
    }


    enum Kind : byte { Number, Text, Formula }

    readonly record struct Entry(Kind Kind, double Number, string Text);

    sealed class Random(ulong seed)
    {
        ulong state = seed * 0x9E3779B97F4A7C15UL + 0x1234567;
        public int Next(int below)
        {
            state ^= state << 13; state ^= state >> 7; state ^= state << 17;
            return (int)((state >> 11) % (ulong)below);
        }
        public bool Chance(int percent) => Next(100) < percent;
        public T Pick<T>(IReadOnlyList<T> from) => from[Next(from.Count)];
    }

    sealed class Model
    {
        public readonly SortedDictionary<(int Sheet, int Row, int Col), Entry> Cells = [];

        public Workbook Build()
        {
            var book = NewBook();
            foreach (var (at, entry) in Cells) Put(book, at, entry);
            return book;
        }
    }

    static Workbook NewBook()
    {
        var book = new Workbook();
        foreach (string name in SheetNames) book.AddSheet(name);
        book.DefineName("Inputs", "S1!$A$1:$A$40");
        book.DefineName("Rate", "'Other Data'!$B$2");
        book.DefineName("Fallback", "IFERROR(1/0,S1!$A$5)");
        book.DefineName("WhenPresent", "LAMBDA(item,IF(item=\"\",,5))");
        book.DefineName("Otherwise", "LAMBDA(item,IFERROR(1/0,item))");
        return book;
    }

    static void Put(Workbook book, (int Sheet, int Row, int Col) at, Entry entry)
    {
        var sheet = book.Sheets[at.Sheet];
        switch (entry.Kind)
        {
            case Kind.Number: sheet.SetNumber(at.Row, at.Col, entry.Number); break;
            case Kind.Text: sheet.SetText(at.Row, at.Col, entry.Text); break;
            default: sheet.SetFormula(at.Row, at.Col, entry.Text); break;
        }
    }

    static string Col(int col) => col < 26 ? ((char)('A' + col)).ToString() : "A" + (char)('A' + col - 26);
    static string Cell(int row, int col) => Col(col) + (row + 1).ToString(CultureInfo.InvariantCulture);
    static string On(int sheet, int own) => sheet == own ? "" : sheet == 0 ? "S1!" : "'Other Data'!";

    /// <summary>Writes formulas. Without loops a formula reads only cells that come before its own: other sheets' inputs, earlier columns, or rows above in its own column.</summary>
    sealed class Writer(Random random, bool loops, Random handed)
    {
        int sheet, row, col;

        public string Scalar(int atSheet, int atRow, int atCol)
        {
            sheet = atSheet; row = atRow; col = atCol;
            string x = One(), y = One(), z = One();
            // Draw the original formula first, so the existing seeds still exercise the same edits,
            // ranges and spills. Replace one fifth of the scalars from an independent random stream.
            string original = Scalar(x, y, z);
            int form = handed.Next(60);
            if (form >= 12) return original;
            string arg = (form % 6) switch
            {
                0 => $"IF({x}=\"\",,5)",
                1 => "Fallback",
                2 => $"LAMBDA(item,IF(item=\"\",,5))({x})",
                3 => $"LAMBDA(item,IFERROR(1/0,item))({x})",
                4 => $"WhenPresent({x})",
                _ => $"Otherwise({x})",
            };
            if (form >= 6) arg = $"LET(v,{arg},v)";
            return form % 2 == 0 ? $"PRODUCT({arg},3)" : $"COUNTA({arg})";
        }

        string Scalar(string x, string y, string z)
        {
            int s = random.Next(2);
            string table = On(s, sheet) + "$A$1:$C$40", keys = On(s, sheet) + "A1:A40", values = On(s, sheet) + "B1:B40", third = On(s, sheet) + "C1:C40";
            switch (random.Next(34))
            {
                case 0: return $"{x}+{y}";
                case 1: return $"{x}*2-{y}/4";
                case 2: return $"SUM({Block()})";
                case 3: return $"AVERAGE({Block()})";
                case 4: { string b = Block(); return $"MAX({b})-MIN({b})"; }
                case 5: { string b = Block(); return $"COUNT({b})+COUNTA({b})*100"; }
                case 6: return $"IF({x}>3,{y},{z})";
                case 7: return $"SUM({On(s, sheet)}{Col(random.Next(Inputs))}:{Col(Inputs - 1)})";
                case 8: return $"COUNTIF({keys},\">\"&{x})";
                case 9: return $"SUMIF({keys},{x},{values})";
                case 10: return $"VLOOKUP({x},{table},{2 + random.Next(2)},FALSE)";
                case 11: return $"MATCH({x},{keys},0)";
                case 12: return $"INDEX({table},1+MOD(ABS(INT(N({x}))),30),{1 + random.Next(3)})";
                case 13: return $"RANK({x},{keys})";
                case 14: return $"OFFSET({On(s, sheet)}$A$1,{random.Next(Deep)},{random.Next(Inputs)})";
                case 15: return $"SUM(OFFSET({On(s, sheet)}$A$1,MOD(ABS(INT(N({x}))),20),0,{1 + random.Next(12)},{1 + random.Next(Inputs)}))";
                case 16: return $"INDIRECT(\"{Col(random.Next(Inputs))}\"&(1+MOD(ABS(INT(N({x}))),30)))";
                case 17: return $"{x}&\"-\"&{y}";
                case 18: return $"IFERROR({x}/{y},-1)";
                case 19: return $"LEN({x})+ISNUMBER({y})";
                case 20: return random.Chance(50) ? "SUM(Inputs)*Rate" : "COUNT(Inputs)+Rate";
                case 21: return random.Chance(50) ? $"NOSUCH({x})+1" : $"VALUE(\"2\")*N({x})";
                case 22: return $"MEDIAN({Block()})";
                case 23: return $"STDEV.S({Block()})";
                case 24: return $"SUMPRODUCT({keys},{values})+SUMPRODUCT({keys},{values},{third})";
                case 25: return $"SUM({keys}*2)+SUM(IF({values}>4,{keys},1))";
                case 26: return random.Chance(50) ? x : $"SINGLE({On(s, sheet)}A1:{Col(random.Next(Inputs))}{Deep})";
                case 27: { int c = Earlier(); return $"SUM({Col(c)}$1:{Col(c)}{row + 1})"; }
                case 28: return $"CORREL({keys},{values})";
                case 29: return $"XLOOKUP({x},{keys},{third},\"none\")";
                case 30: return $"COUNTIFS({keys},\">2\",{values},\"<7\")+AVERAGEIF({keys},\">=\"&N({x}),{values})";
                case 31: return $"PERCENTILE({keys},0.3)+LARGE({values},2)";
                case 32: return $"COUNTBLANK({Block()})+ROWS({Block()})";
                default: return $"SUM({On(s, sheet)}A:{Col(random.Next(Inputs))})+COUNTIF({On(s, sheet)}A:A,{x})";
            }
        }

        public string Array(int atSheet, int atRow, int atCol)
        {
            sheet = atSheet; row = atRow; col = atCol;
            int s = random.Next(2);
            string on = On(s, sheet), x = One();
            int r = random.Next(Rows - 12);
            switch (random.Next(13))
            {
                case 0: return $"SEQUENCE({1 + random.Next(6)})";
                case 1: return $"SEQUENCE(1+MOD(ABS(INT(N({x}))),5))";
                case 2: return $"SEQUENCE(1+MOD(ABS(INT(N({x}))),3),2)";
                case 3: return $"{on}A{r + 1}:A{r + 1 + random.Next(6)}*2";
                case 4: return $"FILTER({on}A1:B12,{on}B1:B12>3,\"none\")";
                case 5: return random.Chance(50) ? $"SORT({on}A1:A8)" : $"SORT({on}A1:B8,2,-1)";
                case 6: return $"UNIQUE({on}C1:C10)";
                case 7: return $"TRANSPOSE({on}A{r + 1}:B{r + 1})";
                case 8: return $"IF({on}A1:A5>3,{on}B1:B5,\"no\")";
                case 9: return $"{on}D1:D{2 + random.Next(4)}";
                case 10: return $"{on}A{r + 1}:B{r + 3}";
                case 11: return x;
                default: return $"{on}B{r + 1}:B{r + 4}&\"!\"";
            }
        }

        public string Reading(int atSheet, int atRow)
        {
            sheet = atSheet; row = atRow; col = Reader;
            int lane = random.Pick(Lanes);
            string anchor = Cell(random.Next(3), lane), column = Col(lane), beside = Col(lane + 1);
            switch (random.Next(9))
            {
                case 0: return $"SUM({anchor}#)";
                case 1: return $"COUNT({column}:{beside})";
                case 2: return $"SUM({column}1:{beside}12)";
                case 3: return Cell(random.Next(8), lane + random.Next(2));
                case 4: return $"INDEX({column}1:{beside}9,{1 + random.Next(6)},{1 + random.Next(2)})";
                case 5: return $"ROWS({anchor}#)*10+COLUMNS({anchor}#)";
                case 6: return $"COUNTA({column}1:{column}{Deep})";
                case 7: return $"IFERROR(MAX({anchor}#),-5)";
                default: return $"{Cell(random.Next(5), lane)}+{One()}";
            }
        }

        int Earlier() => loops ? random.Next(LastFormula + 1) : random.Next(Math.Min(col, LastFormula + 1));

        /// <summary>One cell that the formula may read.</summary>
        string One()
        {
            if (loops)
            {
                int s = random.Next(2);
                int c = random.Chance(8) ? Reader : random.Chance(8) ? random.Pick(Lanes) : random.Next(LastFormula + 1);
                return On(s, sheet) + Cell(random.Next(Rows), c);
            }
            int other = 1 - sheet;
            switch (random.Next(col > LastFormula ? 4 : 5))
            {
                case 0: return On(other, sheet) + Cell(random.Next(Rows), random.Next(Inputs));
                case 1: if (sheet == 1) return "S1!" + Cell(random.Next(Rows), random.Next(LastFormula + 1)); goto default;
                case 2: if (Math.Min(col, LastFormula + 1) > Inputs) return Cell(random.Next(Rows), Inputs + random.Next(Math.Min(col, LastFormula + 1) - Inputs)); goto default;
                case 4: if (row > 0) return Cell(random.Next(row), col); goto default;
                default: return Cell(random.Next(Rows), random.Next(Inputs));
            }
        }

        /// <summary>A rectangle of cells that the formula may read.</summary>
        string Block()
        {
            int limit = loops ? LastFormula + 1 : Math.Min(col, LastFormula + 1);
            int s = sheet;
            if (random.Chance(30))
            {
                s = 1 - sheet;
                if (!loops) limit = s == 0 ? LastFormula + 1 : Inputs;
            }
            int c0 = random.Next(limit), c1 = c0 + random.Next(limit - c0);
            int r0 = random.Next(Rows), r1 = Math.Min(Deep - 1, r0 + random.Next(random.Chance(30) ? Deep : 6));
            bool fixedRows = random.Chance(40);
            string d = fixedRows ? "$" : "";
            return $"{On(s, sheet)}{Col(c0)}{d}{r0 + 1}:{Col(c1)}{d}{r1 + 1}";
        }
    }

    static Entry SomeInput(Random random) => random.Next(100) switch
    {
        < 62 => new Entry(Kind.Number, random.Next(10), ""),
        < 78 => new Entry(Kind.Number, random.Next(1000) / 8.0 - 20, ""),
        _ => new Entry(Kind.Text, 0, random.Pick(new[] { "a", "b", "c", "5", "" })),
    };

    static void Run(int seeds, int steps, bool loops)
    {
        long compared = 0, checkedAsFiles = 0;
        deferred = 0;
        heldMarkers = keptRanges = otherMarks = 0;
        readThemselves = loops;
        int only = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_SEED"), out int one) ? one : 0;
        int skip = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_SKIP"), out int passed) ? passed : 0;
        if (only > 0) (skip, seeds) = (only - 1, 1);
        for (int seed = skip + 1; seed <= skip + seeds; seed++)
        {
            var random = new Random((ulong)seed + (loops ? 1000UL : 0));
            var writer = new Writer(random, loops, new Random((ulong)seed + (loops ? 5000UL : 3000UL)));
            var model = new Model();
            var log = new List<string>();

            // A starting workbook: inputs on both sheets, some formulas, some arrays.
            for (int s = 0; s < 2; s++)
                for (int r = 0; r < Rows; r++)
                    for (int c = 0; c < Inputs; c++)
                        if (!random.Chance(12)) model.Cells[(s, r, c)] = SomeInput(random);
            for (int i = 0; i < 50; i++)
            {
                int s = random.Next(2), r = random.Next(Rows), c = FirstFormula + random.Next(LastFormula - FirstFormula + 1);
                model.Cells[(s, r, c)] = new Entry(Kind.Formula, 0, writer.Scalar(s, r, c));
            }
            for (int i = 0; i < 6; i++)
            {
                int s = random.Next(2), r = random.Next(3), c = random.Pick(Lanes);
                model.Cells[(s, r, c)] = new Entry(Kind.Formula, 0, writer.Array(s, r, c));
            }
            for (int i = 0; i < 6; i++)
            {
                int s = random.Next(2), r = random.Next(Rows);
                model.Cells[(s, r, Reader)] = new Entry(Kind.Formula, 0, writer.Reading(s, r));
            }

            var book = model.Build();
            book.Recalculate();
            var shown = new Shown(book);
            shown.TakeAll();
            Same(book, Fresh(model), seed, 0, log, loops);

            for (int step = 1; step <= steps; step++)
            {
                var (at, entry) = Edit(random, writer, model);
                log.Add(Describe(at, entry));
                Apply(book, model, at, entry);
                shown.Typed(at);
                book.Recalculate();
                shown.TakeRecalculated();
                shown.MustMatch(seed, step, log);
                Same(book, Fresh(model), seed, step, log, loops);
                compared++;

                if (step % 25 != 0) continue;
                AsAFile(book, model, random, seed, step, log);
                checkedAsFiles++;
            }
        }
        T.True(compared == (long)seeds * steps, "every step was compared");
        Console.WriteLine($"      {compared} edits compared with a calculation from scratch; {checkedAsFiles} workbooks reloaded as files. {deferred} unavailable cells before verification, all checked afterwards. {keptRanges} cells of a file's range beside a blank, {otherMarks} cells with another mark. {heldMarkers} internal differences held.");
    }

    static Workbook Fresh(Model model)
    {
        var book = model.Build();
        book.Recalculate();
        return book;
    }

    static ((int Sheet, int Row, int Col) At, Entry? Entry) Edit(Random random, Writer writer, Model model)
    {
        int s = random.Next(2);
        int kind = random.Next(100);
        if (kind < 45)
        {
            var at = (s, random.Chance(4) ? Rows + random.Next(Deep - Rows) : random.Next(Rows), random.Next(Inputs));
            return (at, random.Chance(10) ? null : SomeInput(random));
        }
        if (kind < 65)
        {
            int r = random.Next(Rows), c = FirstFormula + random.Next(LastFormula - FirstFormula + 1);
            return ((s, r, c), new Entry(Kind.Formula, 0, writer.Scalar(s, r, c)));
        }
        if (kind < 72)
        {
            // Take a formula away, or type a value over it.
            var formulas = model.Cells.Where(p => p.Value.Kind == Kind.Formula).Select(p => p.Key).ToList();
            if (formulas.Count > 0)
            {
                var at = random.Pick(formulas);
                return (at, random.Chance(50) ? null : new Entry(Kind.Number, random.Next(10), ""));
            }
        }
        if (kind < 82)
        {
            int r = random.Next(3), c = random.Pick(Lanes);
            return ((s, r, c), random.Chance(15) ? null : new Entry(Kind.Formula, 0, writer.Array(s, r, c)));
        }
        if (kind < 91)
        {
            // Something typed where an array wants to go, or taken away again.
            var at = (s, random.Next(9), random.Pick(Lanes) + random.Next(2));
            return (at, random.Chance(55) ? null : new Entry(Kind.Number, 100 + random.Next(10), ""));
        }
        {
            int r = random.Next(Rows);
            return ((s, r, Reader), random.Chance(15) ? null : new Entry(Kind.Formula, 0, writer.Reading(s, r)));
        }
    }

    static void Apply(Workbook book, Model model, (int Sheet, int Row, int Col) at, Entry? entry)
    {
        if (entry is { } e)
        {
            model.Cells[at] = e;
            Put(book, at, e);
        }
        else
        {
            model.Cells.Remove(at);
            book.Sheets[at.Sheet].Clear(at.Row, at.Col);
        }
    }

    static string Describe((int Sheet, int Row, int Col) at, Entry? entry) =>
        $"{SheetNames[at.Sheet]}!{Cell(at.Row, at.Col)} " + (entry is not { } e ? "cleared" : e.Kind == Kind.Formula ? "=" + e.Text : e.Kind == Kind.Text ? $"\"{e.Text}\"" : e.Number.ToString("R", CultureInfo.InvariantCulture));

    static bool SameValue(in Value a, in Value b) =>
        a.Kind == b.Kind && (a.Kind == ValueKind.Text ? a.Text == b.Text : a.Kind == ValueKind.Empty || a.Number.Equals(b.Number));

    static string Tail(List<string> log) => string.Join("\n        ", log.Skip(Math.Max(0, log.Count - 6)));

    /// <summary>Every cell of two workbooks: value, formula, whether it may enter an analysis, whether an array filled it.</summary>
    static void Same(Workbook a, Workbook b, int seed, int step, List<string> log, bool loops, bool valuesOnly = false, string what = "recalculated and fresh", bool extraHolds = false)
    {
        for (int s = 0; s < a.Sheets.Count; s++)
        {
            Sheet x = a.Sheets[s], y = b.Sheets[s];
            int rows = Math.Max(x.RowCount, y.RowCount), cols = Math.Max(x.ColumnCount, y.ColumnCount);
            for (int c = 0; c < cols; c++)
                for (int r = 0; r < rows; r++)
                {
                    Value v = x.GetValue(r, c), w = y.GetValue(r, c);
                    bool same = SameValue(v, w) && x.HasFormula(r, c) == y.HasFormula(r, c);
                    if (same && !valuesOnly) same = (x.IsUsable(r, c) == y.IsUsable(r, c) || extraHolds && !x.IsUsable(r, c)) &&
                        x.GetState(r, c).Spilled == y.GetState(r, c).Spilled;
                    if (same && valuesOnly && !v.IsEmpty && x.IsUsable(r, c) && !y.IsUsable(r, c)) same = false;
                    if (same) continue;
                    // Before VerifySaved another array may reach through cells of an unconfirmed spill
                    // (Calculator.Loaded). Readers, including transitive dependants, can therefore decline.
                    // Permit a refusal only on the unchecked side. Compare it again with a fresh unverified copy.
                    // After verification both paths below must agree exactly, eligibility and ownership included.
                    if (valuesOnly && v.IsError &&
                        (v.Error == ErrorCode.Unsupported || (v.Error == ErrorCode.Circular && NewCircularDoubt(a, b, s, r, c))) &&
                        !x.IsUsable(r, c) && x.HasFormula(r, c) && y.HasFormula(r, c) &&
                        x.GetFormula(r, c) == y.GetFormula(r, c))
                    {
                        deferred++;
                        continue;
                    }
                    // An array formula of a file that has not been worked out since, and is not calculated, keeps the range that the file
                    // gave it, and says so in each of its cells. Entered here it has its own cell alone, and the others are blanks in doubt.
                    if (v is { IsError: true, Error: ErrorCode.Unsupported } && w.IsEmpty && !y.IsUsable(r, c) && !x.IsUsable(r, c) &&
                        !x.HasFormula(r, c) && !y.HasFormula(r, c) && x.SpillAt(r, c) is { FromFile: true }) { keptRanges++; continue; }
                    // Where formulas read themselves, which cell of a ring is named as the culprit, and which only as one that is not
                    // calculated, depends on where the calculation started. Both workbooks must still show an error there, and neither is for use.
                    if (readThemselves && v.IsError && w.IsError && v.Error is ErrorCode.Circular or ErrorCode.Unsupported && w.Error is ErrorCode.Circular or ErrorCode.Unsupported &&
                        !x.IsUsable(r, c) && !y.IsUsable(r, c) && x.HasFormula(r, c) && y.HasFormula(r, c)) { otherMarks++; continue; }
                    Dump(a, b);
                    throw new Failed($"seed {seed}, step {step}, {x.Name}!{Cell(r, c)} ({what}): {Book.Show(v)}{(x.IsUsable(r, c) ? "" : " [view]")}{(x.GetState(r, c).Spilled ? " [array]" : "")} " +
                                     $"against {Book.Show(w)}{(y.IsUsable(r, c) ? "" : " [view]")}{(y.GetState(r, c).Spilled ? " [array]" : "")}; formula ={x.GetFormula(r, c)} / ={y.GetFormula(r, c)}\n        {Tail(log)}");
                }
        }
        T.Checks++;
    }

    // A circular array can reach farther through an unchecked spill. Require a real blank in
    // this formula's references that only the unchecked copy sees in that circular footprint.
    static bool NewCircularDoubt(Workbook pending, Workbook complete, int s, int row, int col)
    {
        var x = pending.Sheets[s];
        if (!x.HasFormula(row, col) || !pending.Calc.RoomsRead) return false;
        var definition = pending.Formulas.Definition(x.Columns[col]!.Formulas![row] - 1);
        foreach (var reference in definition.Refs)
        {
            if (!reference.Resolve(x, row, col, out var area)) continue;
            var y = complete.Sheets[area.Sheet.Index];
            for (int c = area.Col0; c <= Math.Min(Width - 1, area.Col1); c++)
                for (int r = area.Row0; r <= Math.Min(Deep - 1, area.Row1); r++)
                    if (area.Sheet.GetValue(r, c).IsEmpty && y.GetValue(r, c).IsEmpty &&
                        (pending.Calc.DoubtAt(area.Sheet, r, c, null) & Doubt.Circular) != 0 &&
                        (complete.Calc.DoubtAt(y, r, c, null) & Doubt.Circular) == 0) return true;
        }
        return false;
    }

    static int deferred, heldMarkers, keptRanges, otherMarks;
    /// <summary>The formulas of this run may read themselves.</summary>
    static bool readThemselves;

    static string Marks(Sheet sheet, int r, int c)
    {
        var state = sheet.GetState(r, c);
        return (state.Preview ? " [view]" : "") + (state.Held ? " [held]" : "") + (state.FromFile ? " [file]" : "") + (state.Spilled ? " [array]" : "");
    }

    /// <summary>For looking into a failure: every cell of both workbooks, written to the file FORMULA_TEST_DUMP names.</summary>
    internal static void Dump(Workbook a, Workbook b)
    {
        string? path = Environment.GetEnvironmentVariable("FORMULA_TEST_DUMP");
        if (string.IsNullOrEmpty(path)) return;
        using var file = new StreamWriter(path);
        for (int s = 0; s < a.Sheets.Count; s++)
        {
            Sheet x = a.Sheets[s], y = b.Sheets[s];
            for (int r = 0; r < Math.Max(x.RowCount, y.RowCount); r++)
                for (int c = 0; c < Math.Max(x.ColumnCount, y.ColumnCount); c++)
                {
                    Value v = x.GetValue(r, c), w = y.GetValue(r, c);
                    if (v.IsEmpty && w.IsEmpty && !x.HasFormula(r, c)) continue;
                    bool alike = SameValue(v, w) && x.IsUsable(r, c) == y.IsUsable(r, c) && x.GetState(r, c).Spilled == y.GetState(r, c).Spilled;
                    file.WriteLine($"{(alike ? " " : "*")} {x.Name}!{Cell(r, c)}\t{Book.Show(v)}{Marks(x, r, c)}\t{Book.Show(w)}{Marks(y, r, c)}\t{(x.HasFormula(r, c) ? "=" + x.GetFormula(r, c) : "")}");
                }
        }
        foreach (string room in a.Calc.DoubtsNow().Concat(a.Calc.WantedNow())) file.WriteLine("room, first workbook\t" + room);
        foreach (string room in b.Calc.DoubtsNow().Concat(b.Calc.WantedNow())) file.WriteLine("room, second workbook\t" + room);
    }

    /// <summary>What a page showing the workbook would hold, if it were told only of the cells the engine says it recalculated.</summary>
    sealed class Shown(Workbook book)
    {
        readonly Dictionary<(int, int, int), (Value Value, bool Usable)> cells = [];

        public void TakeAll()
        {
            cells.Clear();
            foreach (var sheet in book.Sheets)
                for (int c = 0; c < sheet.ColumnCount; c++)
                    for (int r = 0; r < sheet.RowCount; r++) Take(sheet, r, c);
        }

        void Take(Sheet sheet, int r, int c)
        {
            Value v = sheet.GetValue(r, c);
            if (v.IsEmpty) cells.Remove((sheet.Index, r, c));
            else cells[(sheet.Index, r, c)] = (v, sheet.IsUsable(r, c));
        }

        public void Typed((int Sheet, int Row, int Col) at) => Take(book.Sheets[at.Sheet], at.Row, at.Col);

        public void TakeRecalculated()
        {
            foreach (var (sheet, col, row0, row1) in book.LastRecalculated)
                for (int r = row0; r <= Math.Min(row1, sheet.RowCount - 1); r++) Take(sheet, r, col);
        }

        public void MustMatch(int seed, int step, List<string> log)
        {
            int found = 0;
            foreach (var sheet in book.Sheets)
                for (int c = 0; c < sheet.ColumnCount; c++)
                    for (int r = 0; r < sheet.RowCount; r++)
                    {
                        Value v = sheet.GetValue(r, c);
                        if (v.IsEmpty)
                        {
                            if (cells.ContainsKey((sheet.Index, r, c))) throw new Failed($"seed {seed}, step {step}: {sheet.Name}!{Cell(r, c)} was emptied and the page was not told\n        {Tail(log)}");
                            continue;
                        }
                        found++;
                        if (!cells.TryGetValue((sheet.Index, r, c), out var shown) || !SameValue(shown.Value, v) || shown.Usable != sheet.IsUsable(r, c))
                            throw new Failed($"seed {seed}, step {step}: {sheet.Name}!{Cell(r, c)} is {Book.Show(v)} and the page was not told\n        {Tail(log)}");
                    }
            if (found != cells.Count) throw new Failed($"seed {seed}, step {step}: the page holds {cells.Count} cells, the workbook {found}\n        {Tail(log)}");
            T.Checks++;
        }
    }

    /// <summary>The workbook as a file would hand it over: every formula with the result that was saved.</summary>
    static Workbook Load(Workbook from, Model model, bool markArrays)
    {
        var book = NewBook();
        // Cells with no ranges for their arrays: which cells an array fills is read off the values.
        book.InfersSavedArrays = !markArrays;
        book.BeginLoad();
        foreach (var source in from.Sheets)
        {
            var sheet = book.Sheets[source.Index];
            for (int c = 0; c < source.ColumnCount; c++)
                for (int r = 0; r < source.RowCount; r++)
                {
                    Value v = source.GetValue(r, c);
                    if (source.HasFormula(r, c)) sheet.LoadFormula(r, c, source.GetFormula(r, c)!, v, hasSaved: true);
                    else if (!v.IsEmpty) sheet.SetValue(r, c, v);
                }
        }
        // An array whose first value is itself #SPILL! (read from a cell that shows it) looks, in a file that does not
        // say which cells its arrays fill, exactly like an array that had no room, and the engine reads it as one: the
        // values below stay as data and nothing is overwritten. Only the array's range in the file tells the two apart,
        // so such an array is marked in both kinds of file here.
        foreach (var source in from.Sheets)
            for (int c = 0; c < source.ColumnCount; c++)
                for (int r = 0; r < source.RowCount; r++)
                    if (source.GetSpillSize(r, c) is { } size && (markArrays || source.GetValue(r, c) is { IsError: true, Error: ErrorCode.Spill }))
                        book.Sheets[source.Index].LoadSpill(r, c, size.Rows, size.Cols);
        book.EndLoad();
        return book;
    }

    static void AsAFile(Workbook book, Model model, Random random, int seed, int step, List<string> log)
    {
        // Loaded with its saved results and checked: nothing differs, and every cell stands as it does in the original.
        foreach (bool markArrays in new[] { false, true })
        {
            var loaded = Load(book, model, markArrays);
            string what = markArrays ? "loaded with its arrays marked, and checked" : "loaded and checked";
            if (markArrays)
            {
                // Opening works out only what changes at every calculation (INDIRECT here); every value is still the file's.
                // Without the arrays marked the check has to come first: an array worked out again before it has been
                // recognised finds its own saved cells in its way.
                loaded.Recalculate();
                int before = deferred;
                Same(loaded, book, seed, step, log, loops: false, valuesOnly: true, what: "as loaded");
                if (deferred != before)
                {
                    var uncheckedTwin = Load(Fresh(model), model, markArrays: true);
                    uncheckedTwin.Recalculate();
                    Same(loaded, uncheckedTwin, seed, step, log, loops: false, what: "both unchecked at opening");
                }
            }
            var differences = loaded.VerifySaved();
            // An unsupported marker can be disputed while other arrays are settling. Even then
            // every permitted value must agree. Require the same refusals after recalculation.
            if (differences.Count != 0 && differences.All(d => d.Saved is { IsError: true, Error: ErrorCode.Unsupported }))
            {
                foreach (var d in differences)
                    T.True(!d.Sheet.IsUsable(d.Row, d.Col) && d.Sheet.GetState(d.Row, d.Col).Held, "no answer in file");
                heldMarkers += differences.Count;
                Same(loaded, book, seed, step, log, loops: false, what: "held internal markers", extraHolds: true);
                loaded.ReleaseHolds();
                loaded.RecalculateAll();
            }
            else if (differences.Count != 0)
            {
                var d = differences[0];
                Dump(loaded, book);
                throw new Failed($"seed {seed}, step {step}: {differences.Count} differences {what}; first {d.Sheet.Name}!{Cell(d.Row, d.Col)} ={d.Sheet.GetFormula(d.Row, d.Col)} at {Cell(d.AtRow, d.AtCol)}: saved {Book.Show(d.Saved)}, here {Book.Show(d.Local)}\n        {Tail(log)}");
            }
            Same(loaded, book, seed, step, log, loops: false, what: what, extraHolds: differences.Count > 0);

            // The checked copy then follows an edit exactly as the original does.
            var probe = new Random((ulong)(seed * 7919 + step));
            var at = (probe.Next(2), probe.Next(Rows), probe.Next(Inputs));
            var entry = SomeInput(probe);
            var twin = model.Build();
            twin.Recalculate();
            Put(twin, at, entry);
            twin.Recalculate();
            Put(loaded, at, entry);
            loaded.Recalculate();
            Same(loaded, twin, seed, step, log, loops: false, what: what + ", then " + Describe(at, entry), extraHolds: differences.Count > 0);

            // A file that is not checked at all still follows the edit: results nothing touched stay as saved.
            if (!markArrays) continue;
            var lazy = Load(book, model, markArrays: true);
            Put(lazy, at, entry);
            lazy.Recalculate();
            int prior = deferred;
            Same(lazy, twin, seed, step, log, loops: false, valuesOnly: true, what: "loaded, not checked, then " + Describe(at, entry));
            if (deferred != prior)
            {
                var uncheckedTwin = Load(Fresh(model), model, markArrays: true);
                Put(uncheckedTwin, at, entry);
                uncheckedTwin.Recalculate();
                Same(lazy, uncheckedTwin, seed, step, log, loops: false, what: "both unchecked, then " + Describe(at, entry));
            }
            var lazyChecks = lazy.VerifySaved();
            if (lazyChecks.Count > 0 && lazyChecks.All(d => d.Saved is { IsError: true, Error: ErrorCode.Unsupported }))
            {
                foreach (var d in lazyChecks)
                    T.True(!d.Sheet.IsUsable(d.Row, d.Col) && d.Sheet.GetState(d.Row, d.Col).Held, "no answer in file on editing");
                heldMarkers += lazyChecks.Count;
                Same(lazy, twin, seed, step, log, loops: false, what: "held internal markers on editing", extraHolds: true);
                lazy.ReleaseHolds();
                lazy.RecalculateAll();
            }
            else if (lazyChecks.Count > 0) throw new Failed($"seed {seed}, step {step}: {lazyChecks.Count} differences verifying after the edit");
            if (lazy.Calc.RoomsRead)
            {
                // Two unchecked arrays can keep each other in doubt via the blanks each could fill.
                // Check every answer before the full calculation that clears those doubts (ForgetDoubts).
                // No value that the checked twin excludes may be usable in this copy.
                Same(lazy, twin, seed, step, log, loops: false, what: "edited, during verification", extraHolds: true);
                lazy.RecalculateAll();
            }
            Same(lazy, twin, seed, step, log, loops: false, what: "loaded, edited then checked " + Describe(at, entry), extraHolds: lazyChecks.Count > 0);
        }

        // One saved result altered: the check finds it, puts it on hold and keeps the file's value.
        var formulas = model.Cells.Where(p => p.Value.Kind == Kind.Formula).Select(p => p.Key).ToList();
        if (formulas.Count == 0) return;
        var victim = random.Pick(formulas);
        var original = book.Sheets[victim.Sheet];
        Value was = original.GetValue(victim.Row, victim.Col);
        if (was.IsError && was.Error == ErrorCode.Unsupported) return;
        var altered = Load(book, model, markArrays: true);
        Value wrong = was.IsNumber ? Value.Num(Math.Abs(was.Number) * 2 + 1) : Value.Num(-12345);
        altered.BeginLoad();
        altered.Sheets[victim.Sheet].LoadFormula(victim.Row, victim.Col, original.GetFormula(victim.Row, victim.Col)!, wrong, hasSaved: true);
        if (original.GetSpillSize(victim.Row, victim.Col) is { } area) altered.Sheets[victim.Sheet].LoadSpill(victim.Row, victim.Col, area.Rows, area.Cols);
        altered.EndLoad();
        var found = altered.VerifySaved();
        var target = altered.Sheets[victim.Sheet];
        bool caught = found.Any(d => d.Sheet == target && d.Row == victim.Row && d.Col == victim.Col);
        if (!caught || !target.GetState(victim.Row, victim.Col).Held || !SameValue(target.GetValue(victim.Row, victim.Col), wrong) || target.IsUsable(victim.Row, victim.Col))
            throw new Failed($"seed {seed}, step {step}: an altered saved result in {SheetNames[victim.Sheet]}!{Cell(victim.Row, victim.Col)} ={original.GetFormula(victim.Row, victim.Col)} " +
                             $"({Book.Show(was)} made {Book.Show(wrong)}) was not put on hold; {found.Count} differences\n        {Tail(log)}");
        T.Checks++;
    }
}
