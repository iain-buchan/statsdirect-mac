using System.Numerics;

namespace StatsDirect.Formulas.Tests;

/// <summary>MINVERSE, MDETERM and the lines of LINEST and TREND where the data leave something open (third review of 1.4.0, findings 3 and 4).</summary>
static class MatrixTests
{
    public static void All()
    {
        NistRegressionTests.All();
        T.Run("NIST Wampler2 exact decimal view and original numeric data", Wampler2);
        T.Run("every inverse and determinant is the exact one rounded once, or is refused", Exactly);
        T.Run("a matrix whose pivots would double at every step", Growing);
        T.Run("matrices whose rows and columns are of very different sizes", FarApart);
        T.Run("a line where x does not vary says y at that x and nothing else", Flat);
        T.Run("a variable is measured against all the others, in whatever order they stand", CloseTogether);
        T.Run("lines through numbers of every size against exact arithmetic", AnySize);
    }

    // NIST StRD, Wampler2. Published decimal observations, not y values
    // calculated by the fitting routine. The exact polynomial has coefficients
    // 10^-j and the residual sum of squares is zero.
    // https://www.itl.nist.gov/div898/strd/lls/data/LINKS/v-Wampler2.shtml
    static void Wampler2()
    {
        double[] y = [1, 1.11111, 1.24992, 1.42753, 1.65984, 1.96875, 2.38336, 2.94117, 3.68928, 4.68559,
            6, 7.71561, 9.92992, 12.75603, 16.32384, 20.78125, 26.29536, 33.05367, 41.26528, 51.16209, 63];
        double[] coefficients = [1e-5, 1e-4, 1e-3, 1e-2, 0.1, 1];
        foreach (string x in new[] { "B1:F21", "B1:B21^{1,2,3,4,5}" })
        {
            var book = new Workbook();
            var s = book.AddSheet("Trial");
            for (int i = 0; i < y.Length; i++)
            {
                s.SetNumber(i, 0, y[i]);
                int power = 1;
                for (int j = 1; j <= 5; j++) s.SetNumber(i, j, power *= i);
            }
            string stats = $"LINEST(A1:A21,{x},TRUE,TRUE)";
            s.SetFormula(0, 7, "=" + stats);
            s.SetFormula(7, 7, $"=LINEST(A1:A21,{x})");
            s.SetFormula(9, 7, $"=TREND(A1:A21,{x})");
            s.SetFormula(0, 14, "=IFERROR(H1,123)");
            s.SetFormula(1, 14, $"=IFERROR(INDEX({stats},1,1),123)");
            book.Recalculate();
            foreach (int change in new[] { 0, 1, -1, 0 })
            {
                s.SetNumber(12, 0, change > 0 ? Math.BitIncrement(y[12]) :
                    change < 0 ? Math.BitDecrement(y[12]) : y[12]);
                book.Recalculate();
                T.True(!s.IsUsable(0, 14) && !s.IsUsable(1, 14), "a displayed exact fit cannot qualify another calculation");
                if (change != 0)
                {
                    T.True(!s.IsUsable(0, 7) && s.GetValue(0, 7) is { IsError: true, Error: ErrorCode.Unsupported },
                        "a change of one representable step is not an exact fit");
                    continue;
                }
                T.True(s.GetSpillSize(0, 7) == (5, 6), x);
                for (int r = 0; r < 5; r++)
                    for (int c = 0; c < 6; c++)
                        T.True(!s.IsUsable(r, 7 + c), $"view only {r},{c}");
                for (int j = 0; j < 6; j++)
                {
                    T.True(s.GetValue(0, j + 7).Number == coefficients[j], $"decimal coefficient {j}");
                    T.True(s.GetValue(1, j + 7) is { IsNumber: true, Number: 0 }, $"standard error {j}");
                    T.True(s.IsUsable(7, j + 7) && Math.Abs(s.GetValue(7, j + 7).Number - coefficients[j])
                        <= 1e-12 * coefficients[j], $"binary coefficient {j}");
                }
                T.True(s.GetValue(2, 7).Number == 1 && s.GetValue(2, 8) is { IsNumber: true, Number: 0 }, "R squared and sy");
                T.True(s.GetValue(3, 7) is { IsError: true, Error: ErrorCode.Num } &&
                    s.GetValue(3, 8).Number == 15, "F has no finite value, residual df 15");
                T.True(Math.Abs(s.GetValue(4, 7).Number - 6602.91858365167) < 1e-11 &&
                    s.GetValue(4, 8) is { IsNumber: true, Number: 0 }, "regression and residual sums of squares");
                for (int i = 0; i < y.Length; i++)
                {
                    T.True(s.GetValue(i, 0).Number == y[i], "raw observation unchanged");
                    T.True(s.IsUsable(9 + i, 7) && Math.Abs(s.GetValue(9 + i, 7).Number - y[i]) <= 1e-12, $"TREND {i}");
                }
            }
        }
    }

    /// <summary>
    /// The exact inverse times the determinant, and the determinant, of a matrix of numbers given in units of 2^unit: taken apart in whole
    /// numbers, without fractions. The determinant is that of the whole numbers. Null: there is no inverse.
    /// </summary>
    static BigInteger[,]? Exact(double[,] matrix, out BigInteger determinant, out int unit)
    {
        int n = matrix.GetLength(0);
        unit = 0;
        foreach (double x in matrix) if (x != 0) unit = Math.Min(unit, Math.ILogB(x) - 52);
        var a = new BigInteger[n, 2 * n];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < n; j++)
            {
                double x = matrix[i, j];
                int e = x == 0 ? 0 : Math.ILogB(x) - 52;
                a[i, j] = x == 0 ? 0 : (BigInteger)Math.ScaleB(x, -e) << (e - unit);
            }
            a[i, n + i] = 1;
        }
        BigInteger before = 1;
        int sign = 1;
        for (int p = 0; p < n; p++)
        {
            int row = p;
            while (row < n && a[row, p].IsZero) row++;
            determinant = 0;
            if (row == n) return null;
            if (row != p)
            {
                for (int j = 0; j < 2 * n; j++) (a[p, j], a[row, j]) = (a[row, j], a[p, j]);
                sign = -sign;
            }
            BigInteger pivot = a[p, p];
            for (int i = 0; i < n; i++)
            {
                if (i == p) continue;
                BigInteger by = a[i, p];
                for (int j = 0; j < 2 * n; j++) a[i, j] = (pivot * a[i, j] - by * a[p, j]) / before;
            }
            before = pivot;
        }
        determinant = sign * before;
        var inverse = new BigInteger[n, n];
        for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) inverse[i, j] = sign * a[i, n + j];
        return inverse;
    }

    /// <summary>Whether x is the double nearest to top / below times 2^power, but for a hair.</summary>
    static bool Is(double x, BigInteger top, BigInteger below, int power)
    {
        if (x == 0) return top.IsZero;
        int e = Math.ILogB(x) - 52;
        BigInteger mine = (BigInteger)Math.ScaleB(x, -e) * below * 1024, its = top * 1024;
        if (e >= power) mine <<= e - power; else its <<= power - e;
        // The last place of x, in the same units.
        BigInteger place = BigInteger.Abs(below) * 1024;
        if (e >= power) place <<= e - power;
        return BigInteger.Abs(mine - its) * 2 <= place + place / 512;
    }

    static double[,] Some(Random r, int kind, int n)
    {
        var m = new double[n, n];
        double[] rows = new double[n], columns = new double[n];
        for (int i = 0; i < n; i++) { rows[i] = r.NextDouble() * 9; columns[i] = Math.ScaleB(1, r.Next(-300, 300)); }
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
                m[i, j] = kind switch
                {
                    0 => r.Next(-9, 10),
                    1 => r.Next(-99, 100) / 10.0,
                    2 => r.NextDouble() - 0.5,
                    3 => Math.ScaleB(r.Next(-3, 4), (int)(rows[i] * 60)) * columns[j],
                    4 => 1.0 / (i + j + 1 + n % 3),
                    5 => j < i ? 0 : r.Next(1, 9) / 3.0,
                    6 => Math.Exp(-(rows[i] - rows[j]) * (rows[i] - rows[j]) * 3),
                    7 => j == n - 1 ? i % 7 + 1 : j > i ? 0 : i == j ? 1 : -1,
                    8 => Math.Pow(0.5, Math.Abs(i - j)),
                    _ => r.Next(2),
                };
        return m;
    }

    static Book With(double[,] m)
    {
        var b = new Book();
        for (int i = 0; i < m.GetLength(0); i++) for (int j = 0; j < m.GetLength(1); j++) b.S.SetNumber(i, j, m[i, j]);
        return b;
    }

    static string Place(int row, int col) => (col < 26 ? "" : $"{(char)('A' + col / 26 - 1)}") + $"{(char)('A' + col % 26)}{row + 1}";

    static void Exactly()
    {
        int more = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_MORE"), out int times) ? times : 1;
        int given = 0, refused = 0, none = 0;
        for (int round = 0; round < 260 * more; round++)
        {
            var r = new Random(7000 + round);
            int kind = round % 10, n = kind == 7 ? 12 + r.Next(9) : 1 + r.Next(round % 40 < 10 ? 14 : 7);
            double[,] m = Some(r, kind, n);
            var b = With(m);
            string all = $"A1:{Place(n - 1, n - 1)}";
            b.F("AA1", $"=MINVERSE({all})").F("Z1", $"=MDETERM({all})");
            b.Calc();
            var inverse = Exact(m, out BigInteger determinant, out int unit);
            Value d = b.V("Z1");
            if (inverse == null)
            {
                none++;
                // Excel gives a determinant close to nothing for some of these, 0 for others: nothing is said but where a row is empty.
                T.True(!b.Usable("Z1") || (d.IsNumber && d.Number == 0), $"round {round}: there is no inverse, and the determinant is {Book.Show(d)}");
                T.True(b.V("AA1").IsError, $"round {round}: there is no inverse, and MINVERSE gives {Book.Show(b.V("AA1"))}");
                continue;
            }
            if (b.Usable("Z1")) T.True(d.IsNumber && Is(d.Number, determinant, 1, n * unit), $"round {round}: the determinant of {n} rows of kind {kind} is {Book.Show(d)}");
            if (!b.Usable("AA1")) { refused++; continue; }
            given++;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    Value v = b.V(Place(i, 26 + j));
                    if (!v.IsNumber || !Is(v.Number, inverse[i, j], determinant, -unit)) { T.True(false, $"round {round}: element {i + 1},{j + 1} of the inverse of {n} rows of kind {kind} is {Book.Show(v)}"); break; }
                }
        }
        T.Note($"{given} inverses are the exact ones, {refused} are refused, and {none} matrices have none.");
        T.True(given > 9 * refused, "few of these are refused");
    }

    static void Growing()
    {
        foreach (int n in (int[])[20, 60, 108, 115, 128])
        {
            var b = With(Some(new Random(1), 7, n));
            string all = $"A1:{Place(n - 1, n - 1)}";
            b.F("GA1", $"=MINVERSE({all})").F("FZ1", $"=MDETERM({all})").F("FZ2", $"=INDEX(MMULT({all},MINVERSE({all})),{n},1)");
            b.Calc();
            // Row i of the matrix times the inverse gives the inverse from the first row down: x(i) = e(i) - x(last) * (i % 7 + 1) + the sum of
            // the rows above. The last one follows from the last row. All of it in fractions.
            for (int j = 0; j < n; j += 7)
            {
                // Each row as (constant, share of the last one), both in whole numbers over 1.
                var known = new BigInteger[n];
                var share = new BigInteger[n];
                BigInteger sumKnown = 0, sumShare = 0;
                for (int i = 0; i < n - 1; i++)
                {
                    known[i] = (i == j ? 1 : 0) + sumKnown;
                    share[i] = -(i % 7 + 1) + sumShare;
                    sumKnown += known[i];
                    sumShare += share[i];
                }
                // The last row: -(sum of the others) + last * its number = 1 where j is the last.
                BigInteger below = (n - 1) % 7 + 1 - sumShare, last = (j == n - 1 ? 1 : 0) + sumKnown;
                int wrong = 0;
                for (int i = 0; i < n; i++)
                {
                    BigInteger top = i == n - 1 ? last : known[i] * below + share[i] * last;
                    Value v = b.S.GetValue(i, 182 + j);
                    if (!v.IsNumber || !Is(v.Number, top, below, 0)) wrong++;
                }
                T.True(wrong == 0, $"{wrong} of {n} elements of column {j + 1} of the inverse are not the exact ones");
                if (j == 0) T.True(b.Usable("FZ1") && Is(b.V("FZ1").Number, below, 1, 0), $"and the determinant of {n} rows is {Book.Show(b.V("FZ1"))}");
            }
            T.True(b.Usable("GA1") && b.Usable("FZ2") && Math.Abs(b.V("FZ2").Number) < 1e-15, "and the matrix times its inverse has next to nothing beside its diagonal");
        }
    }

    static void FarApart()
    {
        var b = new Book();
        b.IsNumber("=MDETERM({1E200,0,0,0;0,1E200,0,0;0,0,1E-200,0;0,0,0,-1E-200})", -0.9999999999999999); b.IsNumber("=MDETERM({1E-200,0,0,0;0,-1E-200,0,0;0,0,1E200,0;0,0,0,1E200})", -0.9999999999999999);
        b.IsNumber("=INDEX(MINVERSE({1E200,0;0,1E-200}),1,1)", 1e-200); b.IsNumber("=INDEX(MINVERSE({1E200,0;0,1E-200}),2,2)", 1e200);
        // Rows and columns in other units, by powers of two: the inverse in the units that go with them, to the last figure.
        var r = new Random(5);
        for (int round = 0; round < 60; round++)
        {
            int n = 2 + r.Next(5);
            double[,] m = Some(r, 2, n), other = new double[n, n];
            int[] rows = Enumerable.Range(0, n).Select(_ => r.Next(-400, 400)).ToArray(), columns = Enumerable.Range(0, n).Select(_ => r.Next(-400, 400)).ToArray();
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) other[i, j] = Math.ScaleB(m[i, j], rows[i] + columns[j]);
            Book x = With(m), y = With(other);
            string f = $"=MINVERSE(A1:{Place(n - 1, n - 1)})";
            x.F("AA1", f); y.F("AA1", f);
            x.Calc(); y.Calc();
            T.True(x.Usable("AA1") == y.Usable("AA1"), $"round {round}: both are for use or neither");
            if (!x.Usable("AA1")) continue;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++) y.Number(Place(i, 26 + j), Math.ScaleB(x.V(Place(i, 26 + j)).Number, -columns[i] - rows[j]));
        }
    }

    /// <summary>
    /// The line's slope and constant, and y at a point, beside whole numbers. x goes from 1E-20 to 1E+300 in one list, as in y; a constant
    /// next to nothing beside them keeps its figures, though in units of the largest number a double does not hold it.
    /// </summary>
    static void AnySize()
    {
        var b = new Book();
        b.IsNumber("=INDEX(LINEST({-1E280;7E-20;8E-20},{1E300;-7;-8}),2)", -3.77366916929816e-37); b.IsNumber("=TREND({-1E280;7E-20;8E-20},{1E300;-7;-8},0)", -3.77366916929816e-37); b.IsNumber("=INDEX(LINEST({-1E280;7E-20;8E-20},{1E300;-7;-8}),1)", -1e-20);
        var any = new Random(11);
        int given = 0, refused = 0;
        double Sized() => any.Next(3) switch { 0 => any.Next(-9, 10), 1 => any.Next(-99, 100) / 10.0, _ => any.Next(-9, 10) * any.Next(4) switch { 0 => 1e250, 1 => 1e-20, 2 => 1e100, _ => 1e30 } };
        for (int round = 0; round < 400; round++)
        {
            int n = 3 + any.Next(6), p = any.Next(4) == 0 ? any.Next(-150, 40) : 0, q = any.Next(4) == 0 ? any.Next(-150, 40) : 0;
            double[] x = new double[n], y = new double[n];
            for (int i = 0; i < n; i++) (x[i], y[i]) = (Math.ScaleB(Sized(), p), Math.ScaleB(Sized(), q));
            if (Array.TrueForAll(x, v => v == x[0])) continue;
            b = new Book();
            for (int i = 0; i < n; i++) { b.S.SetNumber(i, 0, x[i]); b.S.SetNumber(i, 1, y[i]); }
            b.F("D1", $"=INDEX(LINEST(B1:B{n},A1:A{n}),1)").F("D2", $"=INDEX(LINEST(B1:B{n},A1:A{n}),2)").F("D3", $"=TREND(B1:B{n},A1:A{n},A2)").Calc();
            // In whole numbers of 2^-1200: n times the products and squares about the means.
            BigInteger[] X = Array.ConvertAll(x, Steps), Y = Array.ConvertAll(y, Steps);
            BigInteger sx = 0, sy = 0, xx = 0, xy = 0;
            for (int i = 0; i < n; i++) { sx += X[i]; sy += Y[i]; xx += X[i] * X[i]; xy += X[i] * Y[i]; }
            BigInteger below = n * xx - sx * sx, slope = n * xy - sx * sy, constant = sy * xx - sx * xy, there = constant + slope * X[1];
            foreach (var (cell, top) in new[] { ("D1", slope), ("D2", constant), ("D3", there) })
            {
                Value v = b.V(cell);
                if (!v.IsNumber || !b.Usable(cell)) { refused++; continue; }
                given++;
                T.True(Is(v.Number, top, below, cell == "D1" ? 0 : -1200), $"round {round}: {cell} is {Book.Show(v)}; x {string.Join(" ", x)}, y {string.Join(" ", y)}");
            }
        }
        T.Note($"{given} answers of lines are the exact ones, {refused} are refused.");
        T.True(given > 9 * refused, "few of these are refused");
        static BigInteger Steps(double x)
        {
            if (x == 0) return 0;
            int e = Math.ILogB(x) - 52;
            return (BigInteger)Math.ScaleB(x, -e) << (e + 1200);
        }
    }

    /// <summary>
    /// Six variables that are each a share h away from the one before (Codex, 30 December 2026). Beside the one before it every variable has
    /// h of itself left, and beside all of them h^5: at h = 2^-22 a line was given whose residual squares were 1.76 and are 0.5, for use, and
    /// for another order of the columns none. With 0 in the last place the sixth variable is a combination of the others.
    /// </summary>
    static void CloseTogether()
    {
        T.Covers("LINEST LOGEST TREND GROWTH");
        int[][] orders = [[0, 1, 2, 3, 4, 5], [5, 4, 3, 2, 1, 0], [2, 0, 5, 1, 4, 3], [4, 2, 0, 5, 3, 1]];
        double[] wide = [1.7320508075688773, 1.6583123951776999, 1.4142135623730951, 1.3228756555322953, 1, 0.86602540378443865],
            close = [891853.21342514094, 891853.49006661402, 55740.566484383705, 3484.0619971521747, 217.47643550509099, 13.856406460551018];
        foreach (var (h, last, given) in new[] { (1.0, 1.0, true), (0.0625, 0.0625, true), (0.03125, 0.03125, false), (Math.ScaleB(1, -22), Math.ScaleB(1, -22), false), (Math.ScaleB(1, -22), 0.0, false), (0.0625, 0.0, false) })
            foreach (int[] order in orders)
            {
                var b = new Book();
                for (int c = 0; c < 6; c++)
                {
                    char at = (char)('A' + c);
                    int v = order[c];
                    for (int r = 0; r < 8; r++) b.Set($"{at}{r + 1}", r == v - 1 || v == 0 && r == 0 ? 1 : v > 0 && r == v ? (v == 5 ? last : h) : 0);
                    b.Set($"{at}10", v == 5 ? 1 : 0);
                }
                for (int r = 1; r <= 8; r++) b.Set($"K{r}", r);
                void Is(string formula, double value)
                {
                    var v = b.Eval("=" + formula);
                    T.True(v.IsNumber && Math.Abs(v.Number - value) <= 4e-15 * Math.Abs(value) && b.Usable("Z100"), $"{formula}, variables {string.Join(",", order)} at {h}: wanted {value:R}, found {Book.Show(v)}");
                }
                if (given)
                {
                    const string line = "LINEST(K1:K8,A1:F8,TRUE,TRUE)";
                    Is($"INDEX({line},5,2)", 0.5); Is($"INDEX({line},5,1)", 41.5); Is($"INDEX({line},4,1)", 83.0 / 6); Is($"INDEX({line},4,2)", 1); Is($"INDEX({line},3,1)", 41.5 / 42);
                    Is($"INDEX({line},1,7)", 7.5); Is($"INDEX({line},2,7)", 0.5);
                    for (int c = 0; c < 6; c++) Is($"INDEX({line},2,{6 - c})", (h == 1 ? wide : close)[order[c]]);
                    Is("TREND(K1:K8,A1:F8,A10:F10)", h == 1 ? 6 : -16.5); Is("INDEX(TREND(K1:K8,A1:F8),8)", 7.5);
                    // As many numbers to find as there are observations.
                    Is("INDEX(LINEST(K1:K7,A1:F7),7)", 7); Is("INDEX(TREND(K1:K7,A1:F7),3)", 3);
                    continue;
                }
                b.F("M1", "=LINEST(K1:K8,A1:F8,TRUE,TRUE)").F("M8", "=IFERROR(INDEX(M1#,5,2),3)").Calc();
                foreach (string formula in new[]
                {
                    "LINEST(K1:K8,A1:F8,TRUE,TRUE)", "LINEST(K1:K8,A1:F8)", "LOGEST(K1:K8,A1:F8,TRUE,TRUE)", "LOGEST(K1:K8,A1:F8)", "TREND(K1:K8,A1:F8,A10:F10)", "TREND(K1:K8,A1:F8)", "GROWTH(K1:K8,A1:F8,A10:F10)",
                    "GROWTH(K1:K8,A1:F8)", "INDEX(LINEST(K1:K8,A1:F8,TRUE,TRUE),5,2)", "IFERROR(INDEX(LINEST(K1:K8,A1:F8,TRUE,TRUE),5,2),1)", "IFERROR(TREND(K1:K8,A1:F8,A10:F10),1)", "LINEST(K1:K7,A1:F7)", "TREND(K1:K7,A1:F7,A10:F10)", "M8*2",
                })
                {
                    b.Eval("=" + formula);
                    T.True(!b.Usable("Z100"), $"{formula}, variables {string.Join(",", order)} at {h} and {last}: not for use, found {Book.Show(b.V("Z100"))}");
                }
                // Neither the right answer nor the wrong one of a file makes it fit for use.
                foreach (double saved in new[] { 0.5, 1.7640443550129628 })
                {
                    var w = new Workbook { AgreementCountsAsChecked = true };
                    var s = w.AddSheet("Fit");
                    w.BeginLoad();
                    for (int r = 0; r < 8; r++)
                    {
                        for (int c = 0; c < 6; c++) s.SetNumber(r, c, b.S.GetValue(r, c).Number);
                        s.SetNumber(r, 10, r + 1);
                    }
                    s.LoadFormula(0, 12, "INDEX(LINEST(K1:K8,A1:F8,TRUE,TRUE),5,2)", Value.Num(saved), true, false, FormulaKind.Dynamic);
                    s.LoadFormula(1, 12, "IFERROR(M1,3)", Value.Num(saved), true, false, FormulaKind.Dynamic);
                    w.EndLoad();
                    w.Recalculate();
                    w.VerifySaved();
                    T.True(!s.IsUsable(0, 12) && !s.IsUsable(1, 12), $"a saved {saved} for variables {string.Join(",", order)} at {h} and {last}");
                    // Nor does it when somebody takes StatsDirect's own results.
                    w.ReleaseHolds();
                    T.True(!s.IsUsable(0, 12) && !s.IsUsable(1, 12), $"a saved {saved} for variables {string.Join(",", order)} at {h} and {last}, StatsDirect's results taken");
                }
            }
        // The constant is a variable like the others: it is next to the sum of these two, which are at right angles themselves.
        double e = Math.ScaleB(3, -24);
        foreach (bool turned in new[] { false, true })
        {
            var b = new Book();
            string one = turned ? "B" : "A", two = turned ? "A" : "B";
            b.Set(one + "1", 1).Set(two + "1", 0).Set(one + "2", 0).Set(two + "2", 1).Set(one + "3", 1 + e).Set(two + "3", 0).Set(one + "4", 0).Set(two + "4", 1 + e);
            for (int r = 1; r <= 4; r++) b.Set($"D{r}", r);
            foreach (string formula in new[] { "=LINEST(D1:D4,A1:B4,TRUE,TRUE)", "=LINEST(D1:D4,A1:B4)", "=TREND(D1:D4,A1:B4,{1,1})", "=LOGEST(D1:D4,A1:B4)", "=LINEST(D1:D3,A1:B3)" })
            {
                b.Eval(formula);
                T.True(!b.Usable("Z100"), $"{formula} beside a constant: not for use, found {Book.Show(b.V("Z100"))}");
            }
            foreach (var (formula, value) in new[] { ($"=INDEX(LINEST(D1:D4,A1:B4,FALSE),{(turned ? 1 : 2)})", 1.9999999105930168), ($"=INDEX(LINEST(D1:D4,A1:B4,FALSE),{(turned ? 2 : 1)})", 2.9999998211860497), ("=INDEX(LINEST(D1:D4,A1:B4,FALSE,TRUE),5,2)", 3.9999982118609925) })
            {
                var v = b.Eval(formula);
                T.True(v.IsNumber && Math.Abs(v.Number - value) <= 4e-15 * value && b.Usable("Z100"), $"{formula}: wanted {value:R}, found {Book.Show(v)}");
            }
        }
    }

    static void Flat()
    {
        var b = new Book();
        for (int i = 1; i <= 4; i++) b.Set($"A{i}", i).Set($"B{i}", 2).Set($"C{i}", 0);
        void Gives(string formula, double value, bool usable)
        {
            b.F("Z9", formula).Calc();
            T.True(b.V("Z9").IsNumber && Math.Abs(b.V("Z9").Number - value) <= 1e-15 * Math.Abs(value) && b.Usable("Z9") == usable, $"{formula} is {Book.Show(b.V("Z9"))}, {(b.Usable("Z9") ? "for use" : "not for use")}");
        }
        double geometric = Math.Pow(24, 0.25);
        // The mean of y is known at the one x there is, and nothing anywhere else.
        Gives("=TREND(A1:A4,B1:B4,2)", 2.5, true); Gives("=TREND(A1:A4,B1:B4,3)", 2.5, false); Gives("=GROWTH(A1:A4,B1:B4,2)", geometric, true); Gives("=GROWTH(A1:A4,B1:B4,3)", geometric, false);
        Gives("=INDEX(TREND(A1:A4,B1:B4),3)", 2.5, true); Gives("=INDEX(TREND(A1:A4,B1:B4,{2;2}),2)", 2.5, true); Gives("=INDEX(TREND(A1:A4,B1:B4,{2;3}),1)", 2.5, false);
        Gives("=TREND(A1:A4,C1:C4,0)", 2.5, true); Gives("=TREND(A1:A4,C1:C4,1)", 2.5, false); Gives("=TREND(5,2,2)", 5, true); Gives("=TREND(5,2,1)", 5, false);
        // Neither the slope nor the constant.
        Gives("=INDEX(LINEST(A1:A4,B1:B4),1)", 0, false); Gives("=INDEX(LINEST(A1:A4,B1:B4),2)", 2.5, false); Gives("=INDEX(LOGEST(A1:A4,B1:B4),1)", 1, false); Gives("=INDEX(LINEST(5,2),2)", 5, false);
        // A line through nothing has one coefficient to find, and an x that is not 0 is enough for it.
        Gives("=INDEX(LINEST(A1:A4,B1:B4,FALSE),1)", 1.25, true); Gives("=TREND(A1:A4,B1:B4,3,FALSE)", 3.75, true); Gives("=TREND(A1:A4,C1:C4,0,FALSE)", 0, true); Gives("=TREND(A1:A4,C1:C4,1,FALSE)", 0, false);
        // What reads them is held back as they are.
        b.F("D1", "=TREND(A1:A4,B1:B4,3)").F("D2", "=D1*2").F("D3", "=IFERROR(D1,0)").F("D4", "=TREND(A1:A4,B1:B4,2)*2").Calc();
        T.True(!b.Usable("D1") && !b.Usable("D2") && !b.Usable("D3") && b.Usable("D4"), "a formula that reads a line's y at another x is for viewing only");
    }
}
