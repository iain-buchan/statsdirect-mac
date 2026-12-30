using System.Globalization;

namespace StatsDirect.Formulas.Tests;

static class NistRegressionTests
{
    public static void All()
    {
        T.Run("NIST StRD linear models, original predictors and certified statistics", Certified);
        T.Run("exact-fit and constant predictor views cannot become checked through a saved answer", Saved);
        T.Run("polynomial previews use the supplied columns and refuse lost powers", Points);
    }

    static double Number(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    static void Certified()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "nist-linear.tsv"));
        int fields = 0, cases = 0;
        for (int at = 0; at < lines.Length;)
        {
            string line = lines[at++];
            if (line.Length == 0 || line.StartsWith('#')) continue;
            string[] h = line.Split('\t');
            string name = h[0];
            int degree = int.Parse(h[1], CultureInfo.InvariantCulture);
            bool constant = h[2] == "1";
            int n = 0;
            var b = new Workbook();
            var d = b.AddSheet("Data");
            var s = b.AddSheet("Fit");
            b.BeginLoad();
            while (at < lines.Length && lines[at].Length != 0)
            {
                string[] row = lines[at++].Split('\t');
                for (int j = 0; j < row.Length; j++) d.SetNumber(n, j, Number(row[j]));
                n++;
            }
            int k = degree == 0 ? (name == "Longley" ? 6 : 1) : degree;
            string x = degree == 0 ? $"Data!B1:{(char)('B' + k - 1)}{n}" :
                $"Data!B1:B{n}^" + "{" + string.Join(",", Enumerable.Range(1, k)) + "}";
            string args = $"Data!A1:A{n},{x}", c = constant ? "TRUE" : "FALSE";
            s.SetFormula(0, 0, $"LINEST({args},{c},TRUE)", FormulaKind.Dynamic);
            s.SetFormula(6, 0, $"LINEST({args},{c})", FormulaKind.Dynamic);
            s.SetFormula(8, 0, $"TREND({args},,{c})", FormulaKind.Dynamic);
            s.SetFormula(0, 15, "IFERROR(A1,123)");
            b.EndLoad();
            b.Recalculate();
            bool preview = name == "Filip", perfect = name is "Wampler1" or "Wampler2";
            T.True(s.GetSpillSize(0, 0) == (5, k + 1) && s.GetSpillSize(8, 0) == (n, 1), name);
            int index = 3;
            void Check(double value)
            {
                double wanted = Number(h[index++]);
                // NIST used decimal data. A worksheet starts with their nearest binary numbers.
                T.True(value == wanted || double.IsFinite(wanted) && Math.Abs(value - wanted) <= Math.Abs(wanted) * 5e-14,
                    $"{name} field {index - 3}: {value:R} vs {wanted:R}");
                fields++;
            }
            for (int r = 0; r < 2; r++)
                for (int j = constant ? k : k - 1; j >= 0; j--)
                {
                    T.True(s.GetValue(r, j).IsNumber, name);
                    Check(s.GetNumber(r, j));
                }
            for (int r = 2; r <= 4; r++)
                for (int j = 0; j < 2; j++)
                {
                    if (r == 3 && j == 0 && perfect)
                    {
                        T.True(s.GetValue(r, j) is { IsError: true, Error: ErrorCode.Num }, name);
                        Check(double.PositiveInfinity);
                    }
                    else
                    {
                        T.True(s.GetValue(r, j).IsNumber, name);
                        Check(s.GetNumber(r, j));
                    }
                }
            int df = n - (int)s.GetNumber(3, 1) - (constant ? 1 : 0);
            Check(df);
            Check(s.GetNumber(4, 0) / df);
            Check(s.GetNumber(4, 1) / s.GetNumber(3, 1));
            T.True(index == h.Length && s.IsUsable(0, 15) == !(perfect || preview), name);
            for (int j = 0; j <= k; j++)
            {
                T.True(s.GetValue(6, j).IsNumber && s.IsUsable(6, j) == !preview, name);
                if (perfect || preview)
                    for (int r = 0; r < 5; r++) T.True(!s.IsUsable(r, j), name);
            }
            for (int i = 0; i < n; i++)
                T.True(s.GetValue(8 + i, 0).IsNumber && s.IsUsable(8 + i, 0) == !preview, name);
            if (preview)
            {
                T.True(s.GetNumber(0, k) == -1467.4896142297885, "full powers of the original binary x");
                T.True(s.GetNumber(8, 0) == 0.8115567060657058, "first fitted value");
            }
            cases++;
        }
        T.True(fields == 209 && cases == 11, "complete suite");
    }

    static void Saved()
    {
        foreach (var (formula, number, ok) in new (string, double, bool)[] {
            ("INDEX(LINEST({0;1;2;3},{0;1;2;3},TRUE,TRUE),1,1)", 1, false),
            ("INDEX(LINEST({1;2;3;4},{5;5;5;5}),1,1)", 0, false),
            ("TREND({1;2;3;4},{5;5;5;5},9)", 2.5, false),
            ("TREND({1;2;3;4},{5;5;5;5},5)", 2.5, true) })
            foreach (bool agrees in new[] { true, false })
            {
                var b = new Workbook { AgreementCountsAsChecked = true };
                var s = b.AddSheet("Fit");
                b.BeginLoad();
                s.LoadFormula(0, 0, formula, Value.Num(agrees ? number : number + 1), true, false, FormulaKind.Dynamic);
                s.SetFormula(0, 1, "IFERROR(A1,123)");
                b.EndLoad();
                b.Recalculate();
                b.VerifySaved();
                if (agrees) T.True(s.GetNumber(0, 0) == number && s.IsUsable(0, 0) == ok && s.IsUsable(0, 1) == ok, formula);
                else T.True(!s.IsUsable(0, 0) && !s.IsUsable(0, 1), formula + " beside another saved answer");
                // Whoever takes StatsDirect's own results gets no more for use than what is certain.
                b.ReleaseHolds();
                T.True(s.GetNumber(0, 0) == number && s.IsUsable(0, 0) == ok && s.IsUsable(0, 1) == ok, formula + ", StatsDirect's results taken");
            }
        var book = new Workbook();
        var t = book.AddSheet("Small");
        t.SetFormula(0, 0, "LINEST({1E-35;1;2;3},{0;1;2;3},TRUE,TRUE)", FormulaKind.Dynamic);
        book.Recalculate();
        T.True(t.GetValue(0, 0).IsError && !t.IsUsable(0, 0), "the first residual is not zero");
    }

    static void Points()
    {
        var book = new Workbook();
        var s = book.AddSheet("New");
        int[] noise = [-1, 2, 0, -2, 1];
        for (int i = 0; i < 5; i++)
        {
            double t = 1 + (i - 2) / 8192.0;
            s.SetNumber(i, 0, t * t + noise[i]);
            s.SetNumber(i, 1, Math.ScaleB(t, -500));
            s.SetNumber(i, 2, Math.ScaleB(t * t, -1000));
        }
        s.SetNumber(5, 1, Math.ScaleB(1, -540));
        s.SetNumber(5, 2, 0);
        s.SetFormula(0, 4, "TREND(A1:A5,B1:B5^{1,2},B1:B5^{1,2})", FormulaKind.Dynamic);
        s.SetFormula(0, 5, "TREND(A1:A5,B1:C5,B6:C6)", FormulaKind.Dynamic);
        s.SetFormula(0, 6, "TREND(A1:A5,B1:B5^{1,2},B6:B6^{1,2})", FormulaKind.Dynamic);
        book.Recalculate();
        T.True(s.GetNumber(2, 4) == 1 && !s.IsUsable(2, 4), "highly correlated but independent powers");
        T.True(s.GetValue(0, 5) is { IsNumber: true, Number: 0 } && !s.IsUsable(0, 5), "honour explicit zero");
        T.True(!s.IsUsable(0, 6), "a lost power cannot qualify a prediction");
    }
}
