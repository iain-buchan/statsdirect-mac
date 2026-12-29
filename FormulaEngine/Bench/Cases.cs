using System.Globalization;

// The workloads of the timings: what each sheet holds and which edits are made. Bench runs them through the formula
// engine.

static class BenchCases
{
    static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    internal readonly record struct Put(int Sheet, int Row, int Col, double Number, string? Text, bool Formula);

    internal sealed class Case
    {
        public required string Name;
        public required int Size;
        public required string Detail;
        public required string[] Sheets;
        public required List<Put> Puts;
        public required (string What, Func<int, Put> Make)[] Edits;
    }

    internal static Put Num(int sheet, int row, int col, double number) => new(sheet, row, col, number, null, false);
    internal static Put Str(int sheet, int row, int col, string text) => new(sheet, row, col, 0, text, false);
    internal static Put F(int sheet, int row, int col, string formula) => new(sheet, row, col, 0, formula, true);

    /// <summary>The generator of jscrecord.mjs, in the same double arithmetic, so that the sheets hold the same numbers.</summary>
    sealed class MadeNumbers
    {
        double seed = 12345;
        public double Next() { seed = (seed * 1103515245 + 12345) % 2147483648; return seed / 2147483648; }
        public double OneDecimal(double from, double width) => double.Parse((from + width * Next()).ToString("F1", Plain), Plain);
        /// <summary>Rounded to four places, halves upwards.</summary>
        public static double Round4(double v) => Math.Floor(v * 1e4 + 0.5) / 1e4;
    }

    // ---- the cases ----

    internal static Case Patients(int n, bool z)
    {
        var puts = new List<Put>(n * 10 + 16);
        string[] heads = ["ID", "Weight", "Height", "SBP 1", "SBP 2", "BMI", "Change", "Change %", "High", "z"];
        for (int c = 0; c < heads.Length; c++) puts.Add(Str(0, 0, c, heads[c]));
        var rnd = new MadeNumbers();
        for (int r = 1; r <= n; r++)
        {
            int R = r + 1;
            puts.Add(Num(0, r, 0, r));
            puts.Add(Num(0, r, 1, rnd.OneDecimal(50, 50)));
            puts.Add(Num(0, r, 2, 150 + Math.Floor(45 * rnd.Next())));
            puts.Add(Num(0, r, 3, 110 + Math.Floor(70 * rnd.Next())));
            puts.Add(Num(0, r, 4, 105 + Math.Floor(70 * rnd.Next())));
            puts.Add(F(0, r, 5, $"B{R}/(C{R}/100)^2"));
            puts.Add(F(0, r, 6, $"E{R}-D{R}"));
            puts.Add(F(0, r, 7, $"G{R}/D{R}"));
            puts.Add(F(0, r, 8, $"IF(D{R}>=140,1,0)"));
            if (z) puts.Add(F(0, r, 9, $"(B{R}-AVERAGE(B$2:B${n + 1}))/STDEV.S(B$2:B${n + 1})"));
        }
        puts.Add(F(0, 0, 11, $"AVERAGE(F2:F{n + 1})"));
        puts.Add(F(0, 1, 11, $"STDEV.S(F2:F{n + 1})"));
        return new Case
        {
            Name = z ? "patients-z" : "patients", Size = n,
            Detail = z ? "four formulas a row and a z score that reads the whole column" : "four formulas a row, two summaries",
            Sheets = ["Trial"], Puts = puts,
            Edits = [("one weight", k => Num(0, 1, 1, k % 2 == 1 ? 97 : 98))],
        };
    }

    static Case Column(int n, string kinds)
    {
        var which = kinds.Split(',');
        var puts = new List<Put>(n * 5);
        var rnd = new MadeNumbers();
        for (int r = 0; r < n; r++)
        {
            int R = r + 1;
            puts.Add(Num(0, r, 0, rnd.OneDecimal(50, 50)));
            if (which.Contains("z")) puts.Add(F(0, r, 1, $"(A{R}-AVERAGE(A$1:A${n}))/STDEV.S(A$1:A${n})"));
            if (which.Contains("rank")) puts.Add(F(0, r, 2, $"RANK(A{R},A$1:A${n})"));
            if (which.Contains("countif")) puts.Add(F(0, r, 3, $"COUNTIF(A$1:A${n},\">\"&A{R})"));
            if (which.Contains("share")) puts.Add(F(0, r, 4, $"A{R}/SUM(A$1:A${n})"));
            if (which.Contains("countifs")) { puts.Add(Num(0, r, 5, r % 4)); puts.Add(F(0, r, 6, $"COUNTIFS(A$1:A${n},A{R},F$1:F${n},F{R})")); }
            if (which.Contains("running")) puts.Add(F(0, r, 7, $"COUNTIF(A$1:A{R},A{R})"));
        }
        return new Case
        {
            Name = "column-" + kinds.Replace(",", "+"), Size = n,
            Detail = "every row reads the whole column: " + kinds,
            Sheets = ["Trial"], Puts = puts,
            Edits = [("one value", k => Num(0, 1, 0, k % 2 == 1 ? 97.5 : 98.5))],
        };
    }

    static Case WholeColumns(int n)
    {
        var puts = new List<Put>(n * 4);
        var rnd = new MadeNumbers();
        for (int r = 0; r < n; r++)
        {
            int R = r + 1;
            puts.Add(Num(0, r, 0, rnd.OneDecimal(50, 50)));
            puts.Add(F(0, r, 1, $"A{R}/SUM(A:A)"));
            puts.Add(F(0, r, 2, $"COUNTIF(A:A,\">\"&A{R})"));
            puts.Add(F(0, r, 3, $"(A{R}-AVERAGE(A:A))/STDEV.S(A:A)"));
        }
        return new Case
        {
            Name = "whole-columns", Size = n,
            Detail = "every row has three formulas that read A:A",
            Sheets = ["Trial"], Puts = puts,
            Edits = [("the first value", k => Num(0, 0, 0, k % 2 == 1 ? 97.5 : 98.5))],
        };
    }

    static Case Wide(int rows)
    {
        const int cols = 20;
        var puts = new List<Put>(rows * (cols + 1) + 2 * cols);
        var rnd = new MadeNumbers();
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++) puts.Add(Num(0, r, c, rnd.OneDecimal(0, 100)));
            puts.Add(F(0, r, cols, $"SUM(A{r + 1}:T{r + 1})"));
        }
        for (int c = 0; c < cols; c++)
        {
            string letter = ((char)('A' + c)).ToString();
            puts.Add(F(1, 0, c, $"AVERAGE(Data!{letter}1:{letter}{rows})"));
            puts.Add(F(1, 1, c, $"STDEV.S(Data!{letter}1:{letter}{rows})"));
        }
        return new Case
        {
            Name = "numbers-wide", Size = rows * cols,
            Detail = $"{rows:N0} rows of 20 numbers, a sum in every row, a mean and SD under every column",
            Sheets = ["Data", "Summary"], Puts = puts,
            Edits = [("one number", k => Num(0, 0, 0, k % 2 == 1 ? 97.5 : 98.5))],
        };
    }

    static Case Tall(int rows)
    {
        var puts = new List<Put>(rows + 8);
        var rnd = new MadeNumbers();
        for (int r = 0; r < rows; r++) puts.Add(Num(0, r, 0, rnd.OneDecimal(50, 50)));
        puts.Add(F(0, 0, 2, "SUM(A:A)"));
        puts.Add(F(0, 1, 2, $"AVERAGE(A1:A{rows})"));
        puts.Add(F(0, 2, 2, $"STDEV.S(A1:A{rows})"));
        puts.Add(F(0, 3, 2, $"MEDIAN(A1:A{rows})"));
        puts.Add(F(0, 4, 2, "COUNTIF(A:A,\">75\")"));
        puts.Add(F(0, 5, 2, $"PERCENTILE.INC(A1:A{rows},0.9)"));
        return new Case
        {
            Name = "numbers-tall", Size = rows,
            Detail = "one column of numbers with six summaries (sum, mean, SD, median, count, percentile)",
            Sheets = ["Trial"], Puts = puts,
            Edits = [("one number", k => Num(0, 0, 0, k % 2 == 1 ? 97.5 : 98.5))],
        };
    }

    static Case CrossSheet(int n)
    {
        var puts = new List<Put>(n * 5 + 8);
        var rnd = new MadeNumbers();
        puts.Add(Str(1, 0, 0, "Rate"));
        puts.Add(Num(1, 0, 1, 1.5));
        for (int r = 0; r < n; r++)
        {
            int R = r + 1;
            puts.Add(Num(0, r, 0, R));
            puts.Add(Num(0, r, 1, rnd.OneDecimal(50, 50)));
            puts.Add(Num(0, r, 2, rnd.OneDecimal(0, 10)));
            puts.Add(F(2, r, 0, $"Data!B{R}*Settings!$B$1+Data!C{R}"));
            puts.Add(F(2, r, 1, $"A{R}-AVERAGE(A$1:A${n})"));
        }
        puts.Add(F(3, 0, 0, "SUM(Calc!A:A)"));
        puts.Add(F(3, 1, 0, "AVERAGE(Calc!B:B)"));
        puts.Add(F(3, 2, 0, $"MAX(Calc!A1:A{n})"));
        puts.Add(F(3, 3, 0, $"VLOOKUP({n / 2},Data!A1:C{n},2,FALSE)"));
        return new Case
        {
            Name = "cross-sheet", Size = n,
            Detail = "a sheet of formulas that read two other sheets, and a summary sheet that reads it",
            Sheets = ["Data", "Settings", "Calc", "Summary"], Puts = puts,
            Edits =
            [
                ("one data value", k => Num(0, 1, 1, k % 2 == 1 ? 97.5 : 98.5)),
                ("the rate every row reads", k => Num(1, 0, 1, k % 2 == 1 ? 1.25 : 1.75)),
            ],
        };
    }

    static Case Arrays(int n)
    {
        var puts = new List<Put>(n * 2 + 8);
        var rnd = new MadeNumbers();
        for (int r = 0; r < n; r++)
        {
            puts.Add(Num(0, r, 0, rnd.OneDecimal(50, 50)));
            puts.Add(Num(0, r, 1, rnd.Next()));
        }
        puts.Add(F(0, 0, 3, $"SORT(A1:A{n})"));
        puts.Add(F(0, 0, 5, $"FILTER(A1:A{n},B1:B{n}>0.5)"));
        puts.Add(F(0, 0, 7, $"SEQUENCE({n})"));
        puts.Add(F(0, 0, 9, $"UNIQUE(A1:A{n})"));
        puts.Add(F(0, 0, 11, "SUM(D1#)"));
        puts.Add(F(0, 1, 11, "ROWS(F1#)"));
        puts.Add(F(0, 2, 11, "MAX(J1#)"));
        return new Case
        {
            Name = "arrays", Size = n,
            Detail = "SORT, FILTER, SEQUENCE and UNIQUE of a column, each filling the cells below it",
            Sheets = ["Trial"], Puts = puts,
            Edits = [("one number in the column", k => Num(0, 0, 0, k % 2 == 1 ? 97.5 : 98.5))],
        };
    }

    /// <summary>Whole numbers (ages, counts, codes), sorted and filtered: what most worksheets of data hold.</summary>
    static Case ArraysWhole(int n)
    {
        var puts = new List<Put>(n * 2 + 4);
        var rnd = new MadeNumbers();
        for (int r = 0; r < n; r++)
        {
            puts.Add(Num(0, r, 0, Math.Floor(18 + 72 * rnd.Next())));
            puts.Add(Num(0, r, 1, rnd.Next()));
        }
        puts.Add(F(0, 0, 3, $"SORT(A1:A{n})"));
        puts.Add(F(0, 0, 5, $"FILTER(A1:A{n},B1:B{n}>0.5)"));
        return new Case
        {
            Name = "arrays-whole", Size = n,
            Detail = "SORT and FILTER of a column of whole numbers, each filling the cells below it",
            Sheets = ["Trial"], Puts = puts,
            Edits = [("one number in the column", k => Num(0, 0, 0, k % 2 == 1 ? 97 : 98))],
        };
    }

    static Case UniqueFormulas(int n)
    {
        var puts = new List<Put>(n * 2);
        var rnd = new MadeNumbers();
        for (int r = 0; r < n; r++)
        {
            int R = r + 1;
            puts.Add(Num(0, r, 0, rnd.OneDecimal(50, 50)));
            puts.Add(F(0, r, 1, $"A{R}*{1 + R % 977}+{R}"));
        }
        return new Case
        {
            Name = "unlike-formulas", Size = n,
            Detail = "a formula in every row that is unlike every other (its own numbers written into it)",
            Sheets = ["Trial"], Puts = puts,
            Edits = [("one number", k => Num(0, 0, 0, k % 2 == 1 ? 97.5 : 98.5))],
        };
    }

    static Case Statistics(int n)
    {
        // The arguments are plain cells.
        var puts = new List<Put>(n * 10 + 1);
        var rnd = new MadeNumbers();
        puts.Add(Num(0, 0, 11, 12));
        for (int r = 0; r < n; r++)
        {
            int R = r + 1;
            double x = MadeNumbers.Round4(6 * rnd.Next() - 3), p = MadeNumbers.Round4(0.001 + 0.998 * rnd.Next());
            puts.Add(Num(0, r, 0, x));
            puts.Add(Num(0, r, 1, Math.Abs(x)));
            puts.Add(Num(0, r, 2, MadeNumbers.Round4(x * x)));
            puts.Add(Num(0, r, 3, p));
            puts.Add(F(0, r, 4, $"NORM.S.DIST(A{R},TRUE)"));
            puts.Add(F(0, r, 5, $"T.DIST.2T(B{R},$L$1)"));
            puts.Add(F(0, r, 6, $"CHISQ.DIST.RT(C{R},3)"));
            puts.Add(F(0, r, 7, $"NORM.S.INV(D{R})"));
            puts.Add(F(0, r, 8, $"T.INV.2T(D{R},$L$1)"));
            puts.Add(F(0, r, 9, $"F.DIST.RT(C{R},4,20)"));
        }
        return new Case
        {
            Name = "statistics", Size = n,
            Detail = "six probability functions in every row (normal, t, chi-square, F and two inverses)",
            Sheets = ["Trial"], Puts = puts,
            Edits =
            [
                ("one probability", k => Num(0, 0, 3, k % 2 == 1 ? 0.25 : 0.75)),
                ("the degrees of freedom every row reads", k => Num(0, 0, 11, k % 2 == 1 ? 14 : 12)),
            ],
        };
    }

    static Case FilterSequence(int n)
    {
        var puts = new List<Put>(n * 2 + 4);
        var rnd = new MadeNumbers();
        for (int r = 0; r < n; r++)
        {
            puts.Add(Num(0, r, 0, rnd.OneDecimal(50, 50)));
            puts.Add(Num(0, r, 1, rnd.Next()));
        }
        puts.Add(F(0, 0, 5, $"FILTER(A1:A{n},B1:B{n}>0.5)"));
        puts.Add(F(0, 0, 7, $"SEQUENCE({n})"));
        return new Case
        {
            Name = "filter-sequence", Size = n,
            Detail = "FILTER and SEQUENCE alone",
            Sheets = ["Trial"], Puts = puts,
            Edits = [("one number in the column", k => Num(0, 0, 0, k % 2 == 1 ? 97.5 : 98.5))],
        };
    }

    /// <summary>A function this engine does not know (an add-in's), filled down, and totals of the empty cells beside it.</summary>
    static Case UnknownFunction(int n)
    {
        var puts = new List<Put>(n * 4 + 1) { Num(0, 0, 7, 1) };
        for (int r = 0; r < n; r++)
        {
            puts.Add(Num(0, r, 0, r + 1));
            puts.Add(F(0, r, 1, $"MYUDF(A{r + 1},$H$1)"));
            puts.Add(F(0, r, 4, $"SUM(C{r + 1}:D{r + 1})"));
            puts.Add(F(0, r, 5, $"COUNT(C$1:C{r + 1})"));
        }
        return new Case
        {
            Name = "unknown-function", Size = n,
            Detail = "a function the engine does not know on every row, and two totals a row of the empty cells beside it",
            Sheets = ["Trial"], Puts = puts,
            Edits = [("the number one row reads", k => Num(0, n / 2, 0, k)), ("the number every row reads", k => Num(0, 0, 7, k))],
        };
    }

    /// <summary>An array formula on every row that fills the cells to its right, and formulas that read them.</summary>
    static Case ArrayOnEveryRow(int n)
    {
        var puts = new List<Put>(n * 4);
        for (int r = 0; r < n; r++)
        {
            puts.Add(Str(0, r, 0, $"a{r} b{r % 7} {r % 11}"));
            puts.Add(F(0, r, 1, $"TEXTSPLIT(A{r + 1},\" \")"));
            puts.Add(F(0, r, 5, $"LEN(B{r + 1})+LEN(C{r + 1})"));
            puts.Add(F(0, r, 6, $"A{r + 1}&F{r + 1}"));
        }
        return new Case
        {
            Name = "array-on-every-row", Size = n,
            Detail = "TEXTSPLIT of a text on every row, filling three cells, and two formulas a row",
            Sheets = ["Trial"], Puts = puts,
            Edits = [("one text", k => Str(0, n / 2, 0, $"x{k} y z"))],
        };
    }

    /// <summary>Array formulas of which each stands in the way of the one before it.</summary>
    static Case StoppedArrays(int n)
    {
        var puts = new List<Put>(n * 2);
        for (int r = 0; r < n; r++)
        {
            puts.Add(Num(0, r, 0, r + 1));
            puts.Add(F(0, r, 1, $"SEQUENCE(3)*A{r + 1}"));
            puts.Add(F(0, r, 3, $"A{r + 1}*2"));
        }
        return new Case
        {
            Name = "stopped-arrays", Size = n,
            Detail = "an array of three rows on every row, each stopped by the next",
            Sheets = ["Trial"], Puts = puts,
            Edits = [("the number one of them reads", k => Num(0, n / 2, 0, k + 5))],
        };
    }

    internal static readonly (string Name, int[] Sizes, Func<int, Case> Make)[] Cases =
    [
        ("patients", [5000, 20000, 50000, 100000], n => Patients(n, false)),
        ("patients-z", [5000, 20000, 50000, 100000], n => Patients(n, true)),
        ("column-z", [5000, 20000, 100000], n => Column(n, "z")),
        ("column-rank", [5000, 20000, 100000], n => Column(n, "rank")),
        ("column-countif", [5000, 20000, 100000], n => Column(n, "countif")),
        ("column-share", [5000, 20000, 100000], n => Column(n, "share")),
        ("column-countifs", [5000, 20000, 100000], n => Column(n, "countifs")),
        ("column-running", [5000, 20000, 100000], n => Column(n, "running")),
        ("column-z+rank+countif+share", [5000, 20000, 100000], n => Column(n, "z,rank,countif,share")),
        ("whole-columns", [5000, 20000, 100000], WholeColumns),
        ("numbers-wide", [100000, 1000000], cells => Wide(cells / 20)),
        ("numbers-tall", [100000, 1000000], Tall),
        ("cross-sheet", [100000], CrossSheet),
        ("arrays", [10000, 100000], Arrays),
        ("filter-sequence", [10000, 100000], FilterSequence),
        ("arrays-whole", [100000], ArraysWhole),
        ("unlike-formulas", [50000], UniqueFormulas),
        ("statistics", [20000, 100000], Statistics),
        ("unknown-function", [20000, 100000], UnknownFunction),
        ("array-on-every-row", [20000, 100000], ArrayOnEveryRow),
        ("stopped-arrays", [20000, 100000], StoppedArrays),
    ];
}
