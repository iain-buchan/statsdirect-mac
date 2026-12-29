using System.Globalization;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// Arithmetic on whole columns, which the engine works out from the rows in use (WholeColumns). The answers must be those of
/// going through every row: the same formula is asked with the rows written out (A$1:A$60 and A$1:A$80, where two answers
/// alike say that rows below change nothing), or with A1:A1048576, whose rows go with the formula, so that the engine
/// does go through them all.
/// </summary>
static class WholeColumnTests
{
    public static void All()
    {
        int more = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_MORE"), out int asked) && asked > 0 ? asked : 1;
        for (int part = 1; part <= 4; part++) { int which = part; T.Run($"whole columns: each function gives what it gives for every row ({which} of 4)", () => EachFunction(which - 1)); }
        T.RunLong("whole columns: made-up formulas give what they give with the rows written out", () => MadeUp(12 * more));
        T.RunLong("whole columns: edits below, a full column, other sheets, cells that are not for use", Changes);
    }

    const string Every = "A1:A1048576";

    /// <summary>The formula with its whole columns written another way.</summary>
    static string With(string formula, Func<string, string> rows)
    {
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < formula.Length; i++)
            if (i + 2 < formula.Length && formula[i + 1] == ':' && formula[i] is >= 'A' and <= 'E' && formula[i + 2] is >= 'A' and <= 'E' && (i == 0 || !char.IsLetter(formula[i - 1])))
            {
                text.Append(rows(formula[i] + ":" + formula[i + 2]));
                i += 2;
            }
            else text.Append(formula[i]);
        return text.ToString();
    }

    static string Rows(string columns, int last) => $"{columns[0]}$1:{columns[2]}${last}";

    static bool Alike(Value a, Value b) => a.Kind == b.Kind && a.Kind switch
    {
        ValueKind.Number => a.Number == b.Number || Math.Abs(a.Number - b.Number) <= 1e-13 * Math.Max(Math.Abs(a.Number), Math.Abs(b.Number)),
        ValueKind.Boolean => a.Number == b.Number, ValueKind.Text => a.Text == b.Text, ValueKind.Error => a.Error == b.Error, _ => true,
    };

    static Book Data()
    {
        var b = new Book();
        string[] groups = ["x", "y", "z", "x", "X", ""];
        for (int r = 1; r <= 23; r++)
        {
            if (r != 9) b.Set("A" + r, groups[r % 6]);
            if (r is not (4 or 17)) b.Set("B" + r, r * 7 % 11 + (r % 3 == 0 ? 0.5 : 0));
            b.Set("C" + r, r % 5 - 2);
            if (r % 4 != 0) b.Set("D" + r, r * r / 10.0);
        }
        b.Set("E1", "no number").Set("E2", 3).Set("E3", true).Set("E5", 7);
        return b;
    }

    /// <summary>Every function that has a rule for whole columns, where the rows below count for nothing and where they count.</summary>
    static void EachFunction(int part)
    {
        string[] formulas =
        [
            // Nothing below: an empty cell is no "x", and what IF leaves out is no number.
            "SUM((A:A=\"x\")*B:B)", "SUM(IF(A:A=\"x\",B:B))", "SUMSQ((A:A=\"x\")*C:C)", "SUMPRODUCT((A:A=\"x\")*(B:B>5))", "SUMPRODUCT(--(A:A=\"x\"),B:B,D:D)",
            "MAX(IF(A:A=\"x\",B:B))", "MIN(IF(A:A=\"x\",B:B))", "MAX(C:C*-1)", "AND(LEN(A:A)<2)", "OR(B:B*2=9)", "COUNT(IF(A:A=\"x\",B:B))", "COUNT(1/(A:A=\"x\"))",
            "AVERAGE(IF(A:A=\"x\",B:B))", "MEDIAN(IF(A:A=\"x\",B:B))", "PRODUCT(IF(A:A=\"y\",B:B))", "GEOMEAN(IF(B:B>1,B:B))", "HARMEAN(IF(B:B>1,B:B))",
            "STDEV(IF(A:A=\"x\",B:B))", "STDEV.S(IF(A:A=\"x\",B:B))", "STDEV.P(IF(A:A=\"x\",B:B))", "STDEVP(IF(A:A=\"x\",B:B))", "VAR(IF(A:A=\"x\",B:B))", "VAR.S(IF(A:A=\"x\",B:B))",
            "VAR.P(IF(A:A=\"x\",B:B))", "VARP(IF(A:A=\"x\",B:B))", "DEVSQ(IF(A:A=\"x\",B:B))", "AVEDEV(IF(A:A=\"x\",B:B))", "SKEW(IF(A:A=\"x\",B:B))", "SKEW.P(IF(A:A=\"x\",B:B))",
            "KURT(IF(A:A=\"x\",B:B))", "MODE(IF(A:A<>\"\",C:C))", "MODE.SNGL(IF(A:A<>\"\",C:C))", "LARGE(IF(A:A=\"x\",B:B),2)", "SMALL(IF(A:A=\"x\",B:B),2)",
            "SUM(LARGE(IF(A:A=\"x\",B:B),{1,2,3}))", "PERCENTILE(IF(A:A=\"x\",B:B),0.3)", "PERCENTILE.INC(IF(A:A=\"x\",B:B),0.3)", "PERCENTILE.EXC(IF(A:A=\"x\",B:B),0.3)",
            "QUARTILE(IF(A:A=\"x\",B:B),1)", "QUARTILE.INC(IF(A:A=\"x\",B:B),1)", "QUARTILE.EXC(IF(A:A=\"x\",B:B),1)", "TRIMMEAN(IF(A:A=\"x\",B:B),0.4)", "PERCENTRANK(IF(A:A=\"x\",B:B),6)",
            "PERCENTRANK.INC(IF(A:A=\"x\",B:B),6)", "PERCENTRANK.EXC(IF(A:A=\"x\",B:B),6)", "Z.TEST(IF(A:A=\"x\",B:B),4)", "ZTEST(IF(A:A=\"x\",B:B),4)",
            "T.TEST(IF(A:A=\"x\",B:B),IF(A:A=\"y\",B:B),2,3)", "TTEST(IF(A:A=\"x\",B:B),IF(A:A=\"y\",B:B),2,2)", "F.TEST(IF(A:A=\"x\",B:B),IF(A:A=\"y\",B:B))", "FTEST(IF(A:A=\"x\",B:B),IF(A:A=\"y\",B:B))",
            "CORREL(IF(A:A=\"x\",B:B),D:D)", "PEARSON(IF(A:A=\"x\",B:B),D:D)", "SLOPE(IF(A:A=\"x\",B:B),D:D)", "INTERCEPT(IF(A:A=\"x\",B:B),D:D)", "RSQ(IF(A:A=\"x\",B:B),D:D)",
            "STEYX(IF(A:A=\"x\",B:B),D:D)", "COVAR(IF(A:A=\"x\",B:B),D:D)", "COVARIANCE.P(IF(A:A=\"x\",B:B),D:D)", "COVARIANCE.S(IF(A:A=\"x\",B:B),D:D)", "SUMXMY2(IF(A:A=\"x\",B:B),D:D)",
            "SUMX2MY2(IF(A:A=\"x\",B:B),D:D)", "SUMX2PY2(IF(A:A=\"x\",B:B),D:D)", "FORECAST(4,IF(A:A=\"x\",B:B),D:D)", "FORECAST.LINEAR(4,IF(A:A=\"x\",B:B),D:D)",
            "CONCAT(IF(A:A=\"x\",B:B,\"\"))", "TEXTJOIN(\",\",TRUE,IF(A:A=\"x\",B:B,\"\"))", "MATCH(1,(A:A=\"y\")*(B:B>5),0)", "INDEX(D:D,MATCH(1,(A:A=\"y\")*(B:B>5),0))", "MATCH(\"XX\",A:A&A:A,0)",
            "XMATCH(1,(A:A=\"y\")*(B:B>5))", "XLOOKUP(1,(A:A=\"y\")*(B:B>5),D:D)", "XLOOKUP(\"x7\",A:A&B:B,C:C,\"none\")", "SUM(XLOOKUP(1,(A:A=\"y\")*(B:B>5),A:D))", "VLOOKUP(6,IF(B:B>5,B:B*1),1,FALSE)",
            "LOOKUP(2,1/(A:A<>\"\"),B:B)", "LOOKUP(2,1/(A:A=\"y\"),A:A)", "LOOKUP(2,1/((A:A=\"x\")*(B:B>5)),D:D)", "SUM(FILTER(B:B,A:A=\"x\"))", "ROWS(FILTER(A:D,(A:A=\"x\")*(B:B>3)))",
            "ARRAYTOTEXT(UNIQUE(A:A))", "ARRAYTOTEXT(SORT(UNIQUE(FILTER(A:A,A:A<>\"\"))))", "ARRAYTOTEXT(UNIQUE(A:A&\"\"))", "SUMPRODUCT((A:A<>\"\")/COUNTIF(A:A,A:A&\"\"))", "SUM(IFERROR(D:D/C:C,0))",
            "SUM(IFNA(IF(A:A=\"x\",NA(),C:C),0))", "SUM(CHOOSE(1+(A:A=\"x\"),0,B:B))", "SUM(LEN(A:A))", "SUM(ISNUMBER(MATCH(A:A,{\"x\",\"z\"},0))*B:B)", "SUMPRODUCT((A:A=\"x\")*(B:C))", "SUM(ROUND(B:B/3,2)*(MOD(C:C,2)=0))",
            "MAX(IF(A:A=\"x\",IF(C:C>0,B:B)))", "SUM(LARGE((A:A=\"x\")*B:B,{1;2}))", "SUM((A:A=A3)*(B:B>=B2))", "SUM((A:A=\"x\")*E:E)", "SUM(IF(A:A=\"x\",1/C:C))", "SUM(-(A:A=\"x\"))", "COUNT(IF(NOT(A:A<>\"x\"),B:B))", "SUM(IFS(A:A=\"x\",B:B,TRUE,0))", "SUM(SWITCH(A:A,\"x\",B:B,\"y\",1,0))", "SUM((A:A=\"x\")*10%)",
            // The rows below count.
            "SUM((A:A=\"\")*1)", "SUMSQ(B:B+1)", "SUMPRODUCT((A:A=\"\")*1,C:C+1)", "MAX((A:A=\"\")*5)", "MIN(B:B*1)", "AND(LEN(A:A)>0)", "OR(A:A=\"\")", "COUNT(B:B*1)", "AVERAGE(C:C*1)", "MEDIAN(C:C+0)", "PRODUCT(IF(A:A=\"\",1,2))",
            "STDEV(C:C*1)", "VAR.P(B:B*1)", "DEVSQ(C:C*1)", "AVEDEV(C:C*1)", "SKEW(C:C*1)", "KURT(C:C*1)", "MODE(C:C*1)", "LARGE(C:C*1,3)", "SMALL(C:C*1,3)", "PERCENTILE(C:C*1,0.999999)", "QUARTILE(C:C*1,4)",
            "TRIMMEAN(C:C*1,0.1)", "PERCENTRANK(C:C*1,1,9)", "CORREL(B:B*1,C:C*1)", "SLOPE(B:B*1,C:C*1)", "SUMXMY2(B:B+1,C:C*1)", "FORECAST(4,B:B*1,C:C*1)", "MATCH(\"\",A:A&\"\",0)", "MATCH(0,B:B*1,0)", "XMATCH(0,D:D*1)",
            "XLOOKUP(\"\",A:A&B:B,C:C)", "LOOKUP(2,1/(A:A=\"\"),B:B)", "ROWS(FILTER(B:B,A:A=\"\"))", "SUM(FILTER(C:C,B:B<100))", "GEOMEAN(C:C*0+2)", "HARMEAN(C:C*0+2)",
            // Rows of their own beside whole columns, and answers that turn on the row.
            "SUM((A:A=\"x\")*{1;2;3})", "SUM(IFERROR((A:A=\"x\")*B1:B5,0))", "MAX((A:A<>\"\")*ROW(A:A))", "SUM((A:A=\"x\")*ROW(A:A))", "SUM(OFFSET(A1,0,1,3)*(A1:A3=\"x\"))", "SUM((A:A=\"x\")*COLUMN(B:B))",
        ];
        var b = Data();
        int row = 3;
        foreach (string f in formulas.Where((_, k) => k % 4 == part))
        {
            b.S.SetFormula(row, 9, "=" + f, FormulaKind.Dynamic, 1, 1);
            b.S.SetFormula(row, 12, "=" + With(f, c => $"{c[0]}1:{c[2]}1048576"), FormulaKind.Dynamic, 1, 1);
            b.Calc();
            Value quick = b.S.GetValue(row, 9), full = b.S.GetValue(row, 12);
            T.True(Alike(quick, full), $"{f} is {Book.Show(quick)}; gone through row by row {Book.Show(full)}");
            T.True(b.S.IsUsable(row, 9) == b.S.IsUsable(row, 12), $"{f}: for use {b.S.IsUsable(row, 9)}; gone through row by row {b.S.IsUsable(row, 12)}");
            b.S.Clear(row, 9); b.S.Clear(row, 12);
        }
        if (part == 0) T.Note($"{formulas.Length} formulas on whole columns, each beside the same gone through row by row.");
    }

    // ---- formulas made up at random ----

    const int Used = 40;

    static Value Cell(Random any, int column) => column switch
    {
        0 => any.Next(9) switch { 0 => Value.Empty, 1 => Value.Str(""), 2 => Value.Num(any.Next(3)), 3 => Value.Bool(any.Next(2) == 0), _ => Value.Str(new[] { "x", "y", "X", "xy", "3" }[any.Next(5)]) },
        1 => any.Next(10) == 0 ? Value.Empty : Value.Num(any.Next(20) - 4),
        2 => any.Next(12) == 0 ? Value.Str("n/a") : Value.Num(any.Next(1000) / 8.0),
        3 => any.Next(40) == 0 ? Value.Err(ErrorCode.Div0) : any.Next(3) == 0 ? Value.Empty : Value.Num(any.Next(6)),
        _ => any.Next(5) == 0 ? Value.Bool(any.Next(2) == 0) : Value.Num(any.Next(4)),
    };

    static string Column(Random any, int from = 0, int to = 4) { char c = (char)('A' + from + any.Next(to - from + 1)); return $"{c}:{c}"; }

    static string One(Random any) => any.Next(8) switch
    {
        0 => "\"x\"", 1 => "\"\"", 2 => "0", 3 => $"A${1 + any.Next(Used)}", 4 => $"B${1 + any.Next(Used)}", 5 => "TRUE", _ => any.Next(9).ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>A part that says yes or no for each row.</summary>
    static string Test(Random any, int depth) => any.Next(9) switch
    {
        0 => $"ISNUMBER({Column(any)})", 1 => $"ISBLANK({Column(any)})", 2 => $"NOT({Test(any, depth)})", 3 when depth > 0 => $"(({Test(any, depth - 1)})*({Test(any, depth - 1)})>0)",
        4 => $"(LEN({Column(any)}){Compare(any)}{any.Next(3)})", 5 => $"ISNUMBER(MATCH({Column(any)},{{\"x\",3,\"y\"}},0))", 6 when depth > 0 => $"({Number(any, depth - 1)}{Compare(any)}{Number(any, 0)})",
        _ => $"({Column(any)}{Compare(any)}{One(any)})",
    };

    static string Compare(Random any) => any.Next(6) switch { 0 => "<", 1 => ">", 2 => "<=", 3 => ">=", 4 => "<>", _ => "=" };

    /// <summary>A part that is a number for each row, or an error.</summary>
    static string Number(Random any, int depth) => depth == 0 ? Column(any, 1, 4) : any.Next(12) switch
    {
        0 => $"({Test(any, depth - 1)}*{Number(any, depth - 1)})", 1 => $"(--{Test(any, depth - 1)})", 2 => $"IF({Test(any, depth - 1)},{Number(any, depth - 1)})", 3 => $"IF({Test(any, depth - 1)},{Number(any, depth - 1)},{any.Next(4)})",
        4 => $"IFERROR({Number(any, depth - 1)}/{Number(any, 0)},{any.Next(2)})", 5 => $"ABS({Number(any, depth - 1)})", 6 => $"MOD({Number(any, 0)},{2 + any.Next(3)})", 7 => $"({Number(any, depth - 1)}-{Number(any, 0)})",
        8 => $"ROUND({Number(any, 0)}/3,{any.Next(3)})", 9 => $"IF({Test(any, 0)},{Column(any)},\"\")", 10 => $"COUNTIF({Column(any)},{Column(any)})", _ => $"({Number(any, depth - 1)}*{any.Next(5)})",
    };

    static string Whole(Random any)
    {
        string N() => Number(any, 1 + any.Next(2)); string Q() => Test(any, any.Next(2));
        string If() => $"IF({Q()},{Number(any, any.Next(2))})";
        return any.Next(30) switch
        {
            0 or 1 or 2 => $"SUM({N()})", 3 or 4 => $"SUMPRODUCT({Q()}*{Q()})", 5 => $"SUMPRODUCT(--{Q()},{Column(any, 1, 4)})", 6 => $"SUMPRODUCT({Q()}*{Q()},{N()})", 7 => $"COUNT({N()})", 8 => $"AVERAGE({If()})",
            9 => $"MAX({N()})", 10 => $"MIN({If()})", 11 => $"MATCH({any.Next(3)},{Q()}*{Q()},0)", 12 => $"INDEX({Column(any)},MATCH(1,{Q()}*{Q()},0))", 13 => $"XLOOKUP(1,{Q()}*{Q()},{Column(any)},\"none\")",
            14 => $"LOOKUP(2,1/{Q()},{Column(any)})", 15 => $"LOOKUP({any.Next(9)},{N()},{Column(any)})", 16 => $"ROWS(FILTER({Column(any)},{Q()},0))", 17 => $"SUM(FILTER({Column(any, 1, 4)},{Q()}*{Q()},0))", 18 => $"ARRAYTOTEXT(UNIQUE({Column(any)}))",
            19 => $"ARRAYTOTEXT(UNIQUE({N()}))", 20 => $"TEXTJOIN(\"-\",TRUE,IF({Q()},{Column(any)},\"\"))", 21 => $"MEDIAN({If()})", 22 => $"STDEV.S({If()})", 23 => $"SUM(LARGE({If()},{{1,2}}))", 24 => $"PERCENTILE({If()},0.4)",
            25 => $"CORREL({If()},{Column(any, 1, 4)})", 26 => $"SUMXMY2({N()},{Column(any, 1, 4)})", 27 => $"AND({Q()})", 28 => $"XMATCH(TRUE,{Q()})", _ => $"SUM({N()})/COUNT({If()})",
        };
    }

    static void MadeUp(int seeds)
    {
        var wrong = new System.Collections.Concurrent.ConcurrentQueue<string>();
        int asked = 0, through = 0, done = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // Where the rows below count the engine goes through them all, and that takes its time: a long run ends after forty seconds.
        Parallel.For(1, seeds + 1, new ParallelOptions { MaxDegreeOfParallelism = seeds > 12 ? 8 : 2 }, seed =>
        {
            if (clock.Elapsed.TotalSeconds > 40) return;
            var (formulas, full) = Compare(seed, wrong.Enqueue);
            Interlocked.Add(ref asked, formulas); Interlocked.Add(ref through, full); Interlocked.Increment(ref done);
        });
        foreach (string what in wrong.Order(StringComparer.Ordinal).Take(20)) T.Note(what);
        T.True(wrong.IsEmpty, $"{wrong.Count} of {asked} made-up formulas differ from the same gone through row by row; the first: {(wrong.TryPeek(out string? first) ? first : "")}");
        T.Note($"{asked} made-up formulas on whole columns in {done} worksheets, {through} of them beside the same gone through row by row.");
    }

    static (int Formulas, int Full) Compare(int seed, Action<string> wrong)
    {
        var any = new Random(seed);
        var b = new Book();
        for (int r = 0; r < Used; r++)
            for (int c = 0; c < 5; c++)
            {
                Value v = Cell(any, c);
                // Some cells are for viewing only, and some are formulas.
                if (v.IsNumber && any.Next(60) == 0) b.S.SetFormula(r, c, "=VALUE(\"" + v.Number.ToString(CultureInfo.InvariantCulture) + "\")");
                else if (v.IsNumber && any.Next(30) == 0) b.S.SetFormula(r, c, "=" + v.Number.ToString(CultureInfo.InvariantCulture) + "+0");
                else if (v.IsNumber) b.S.SetNumber(r, c, v.Number); else if (v.IsText) b.S.SetText(r, c, v.Text!); else if (v.IsBoolean) b.S.SetBoolean(r, c, v.Boolean); else if (v.IsError) b.S.SetFormula(r, c, "=1/0");
            }
        // An array formula that has no room, in one of the columns: its cells are no blanks to rely on.
        if (seed % 3 == 0) { int c = any.Next(5); b.S.SetFormula(Used + 2, c, "=SEQUENCE(6)"); b.S.SetNumber(Used + 5, c, 1); }
        const int count = 100;
        var formulas = new (string Text, int Row, FormulaKind Kind)[count];
        for (int k = 0; k < count; k++)
        {
            formulas[k] = (Whole(any), any.Next(Used + 5), any.Next(4) switch { 0 => FormulaKind.Ordinary, 1 => FormulaKind.Fixed, _ => FormulaKind.Dynamic });
            for (int way = 0; way < 2; way++)
                b.S.SetFormula(formulas[k].Row, 10 + 4 * k + way, "=" + With(formulas[k].Text, c => Rows(c, way == 0 ? 60 : 80)), formulas[k].Kind, 1, 1);
        }
        b.Calc();
        int below = 0, asked = 0, left = seed <= 12 ? 3 : 0;
        for (int k = 0; k < count; k++)
        {
            var (text, row, kind) = formulas[k];
            Value a = b.S.GetValue(row, 10 + 4 * k), c = b.S.GetValue(row, 11 + 4 * k);
            bool usable = b.S.IsUsable(row, 10 + 4 * k);
            bool alike = Alike(a, c) && !(a.IsError && a.Error == ErrorCode.Unsupported);
            // Where the rows below count, the engine goes through them all: only a few of those.
            if (!alike && left-- <= 0) continue;
            asked++;
            b.S.SetFormula(row, 12 + 4 * k, "=" + text, kind, 1, 1);
            b.Calc();
            Value quick = b.S.GetValue(row, 12 + 4 * k);
            if (!alike || !Alike(quick, a) || b.S.IsUsable(row, 12 + 4 * k) != usable)
            {
                below++;
                b.S.SetFormula(row, 13 + 4 * k, "=" + With(text, r => $"{r[0]}1:{r[2]}1048576"), kind, 1, 1);
                b.Calc();
                Value full = b.S.GetValue(row, 13 + 4 * k);
                if (!Alike(quick, full)) wrong($"seed {seed}, {kind} in row {row + 1}: {text} is {Book.Show(quick)}; gone through row by row {Book.Show(full)}");
                if (b.S.IsUsable(row, 12 + 4 * k) != b.S.IsUsable(row, 13 + 4 * k))
                    wrong($"seed {seed}, {kind} in row {row + 1}: {text}: for use {b.S.IsUsable(row, 12 + 4 * k)}; gone through row by row {b.S.IsUsable(row, 13 + 4 * k)}");
            }
        }
        return (asked, below);
    }

    // ---- what happens afterwards ----

    static void Changes()
    {
        var b = Data();
        b.F("J1", "=SUMPRODUCT((A:A=\"x\")*(B:B>5))").F("J2", "=SUM((A:A=\"\")*1)").F("J3", "=INDEX(C:C,MATCH(1,(A:A=\"q\")*(B:B=2),0))").F("J4", "=LOOKUP(2,1/(A:A<>\"\"),B:B)");
        b.Calc();
        double before = b.V("J1").Number, blanks = b.V("J2").Number;
        T.True(b.Usable("J1") && b.Usable("J2"), "for use");
        b.Error("J3", ErrorCode.NA, "no such row yet");
        // Far below the rows in use, and in the last row of all.
        b.Set("A5000", "x").Set("B5000", 9).Set("A900000", "q").Set("B900000", 2).Set("C900000", 77).Calc();
        b.Number("J1", before + 1, "a row typed far below"); b.Number("J2", blanks - 2, "two blanks less"); b.Number("J3", 77, "found in row 900,000"); b.Number("J4", 2, "the last row that is filled");
        b.Set("A1048576", "x").Set("B1048576", 8).Calc();
        b.Number("J1", before + 2, "the last row of the worksheet"); b.Number("J4", 8, "the last row of the worksheet is the last that is filled");
        b.Clear("A1048576").Clear("B1048576").Clear("A900000").Clear("B900000").Clear("C900000").Clear("A5000").Clear("B5000").Calc();
        b.Number("J1", before, "all taken away again"); b.Number("J2", blanks, "all taken away again"); b.Error("J3", ErrorCode.NA, "all taken away again");
        // A cell that is for viewing only makes the total so, and one that is not calculated the total not calculated.
        b.F("B2", "=VALUE(\"9\")").Calc();
        T.True(!b.Usable("J1") && b.Usable("J2"), "a total with a cell for viewing only is for viewing only, and one without it is not");
        b.F("B2", "=NOSUCHFUNCTION(1)").Calc();
        T.True(!b.Usable("J1"), "a function that is not known here");
        b.Set("B2", 3).Calc();
        T.True(b.Usable("J1"), "typed over");
        // An array formula without room, beside the columns and then in one of them.
        b.F("E60", "=SEQUENCE(9)").Set("E64", 1).Calc();
        T.True(b.Usable("J1") && b.Usable("J2"), "an array without room in another column");
        b.F("B60", "=SEQUENCE(9)").Set("B64", 1).Calc();
        T.True(!b.Usable("J1") && b.Usable("J2"), "an array without room in a column that is read");
        b.Clear("B60").Clear("B64").Clear("E60").Clear("E64").Calc();
        T.True(b.Usable("J1"), "the array taken away");
        // Columns of another worksheet, more columns than one, and a formula within the column's rows but not in it.
        var other = b.W.AddSheet("Other");
        for (int r = 0; r < 5; r++) { other.SetText(r, 0, r % 2 == 0 ? "a" : "b"); other.SetNumber(r, 1, r); other.SetNumber(r, 2, 10 * r); }
        b.F("K1", "=SUM((Other!A:A=\"a\")*Other!B:C)").F("K2", "=SUM((Other!A:A=\"a\")*(A:A=\"x\"))").Calc();
        b.Number("K1", 66, "two columns of another worksheet"); T.True(b.Usable("K1"), "for use");
        b.Number("K2", 1, "columns of two worksheets, row by row");
        // A name for a whole column, and a formula that asks for the same in each of several cells.
        b.W.DefineName("Group", "=Sheet1!$A:$A"); b.W.DefineName("Amount", "=Sheet1!$B:$B");
        b.F("K3", "=SUM((Group=\"x\")*Amount)").F("K4", "=SUM((A:A=\"x\")*B:B)").F("K5", "=LET(g,A:A,SUM((g=\"x\")*B:B))").Calc();
        T.True(Alike(b.V("K3"), b.V("K4")) && Alike(b.V("K5"), b.V("K4")), $"by a name {Book.Show(b.V("K3"))}, in LET {Book.Show(b.V("K5"))}, written out {Book.Show(b.V("K4"))}");
        // A whole column of results.
        var full = new Book();
        full.Set("A1", 1).Set("A2", 2).Set("A5", 5).F("C1", "=A:A*2").F("D1", "=SUM(C:C)").F("E1", "=COUNT(C:C)").F("F1", "=A:B*2").Calc();
        full.Number("C2", 4); full.Number("C3", 0, "an empty cell times two"); full.Number("C1048576", 0, "the last row"); full.Number("D1", 16); full.Number("E1", 1048576);
        T.True(full.Usable("C2") && full.Usable("D1"), "for use");
        full.Error("F1", ErrorCode.Unsupported, "two whole columns of results are not filled in"); full.Empty("G2");
        full.Set("A2", 10).Calc(); full.Number("C2", 20); full.Number("D1", 32);
    }
}
