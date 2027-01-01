using System.Globalization;
using System.Numerics;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// What sums come to in exact arithmetic, rounded once: whole numbers of any length, in steps of 2^-1074 (products in
/// steps of 2^-2148). This is another way than the engine's own.
/// </summary>
static class Exactly
{
    public static double Sum(IEnumerable<double> numbers) => Rounded(Total(numbers, out _), 1, 1074);
    public static double Mean(IEnumerable<double> numbers) { var total = Total(numbers, out int count); return Rounded(total, count, 1074); }
    public static double Products(IEnumerable<(double X, double Y)> pairs)
    {
        BigInteger total = 0;
        foreach (var (x, y) in pairs) total += Steps(x) * Steps(y);
        return Rounded(total, 1, 2148);
    }

    static BigInteger Total(IEnumerable<double> numbers, out int count)
    {
        BigInteger total = 0;
        count = 0;
        foreach (double x in numbers) { total += Steps(x); count++; }
        return total;
    }

    /// <summary>The number in steps of 2^-1074.</summary>
    internal static BigInteger Steps(double x)
    {
        long bits = BitConverter.DoubleToInt64Bits(x), figures = bits & 0xFFFFFFFFFFFFF;
        int size = (int)(bits >> 52 & 0x7FF);
        if (size > 0) { figures |= 1L << 52; size--; }
        return (BigInteger)(bits < 0 ? -figures : figures) << size;
    }

    /// <summary>The double nearest to total / by · 2^-power, the even one of two that are as near.</summary>
    static double Rounded(BigInteger total, long by, int power)
    {
        if (total.IsZero) return 0;
        BigInteger size = BigInteger.Abs(total), divisor = by;
        int shift = (int)(size.GetBitLength() - divisor.GetBitLength()) - 58;
        if (shift > 0) divisor <<= shift; else size <<= -shift;
        long figures = (long)BigInteger.DivRem(size, divisor, out BigInteger rest);
        if (!rest.IsZero) figures |= 1;
        double value = Math.ScaleB((double)figures, shift - power);
        return Math.Abs(value) < 2.2250738585072014E-308 ? 0 : total.Sign * value;
    }
}

/// <summary>Totals, means and sums of products: the exact total of the numbers, rounded once, whatever their order and size.</summary>
static class TotalTests
{
    public static void All()
    {
        T.Run("a total does not depend on the order of its numbers", Orders);
        T.Run("numbers that almost cancel keep the figures of what is left", Cancelled);
        T.Run("nothing as a total: for use where the decimals cancel, for viewing only where that cannot be told", Nothing);
        T.Run("a saved total that lost its figures is held, with everything that reads it", Lost);
        T.Run("a saved total that differs in its last figures alone is not held", LastFiguresAlone);
        T.Run("totals of random lists against exact arithmetic", Lists);
    }

    static void Gives(Book b, string formula, double expected, bool usable = true)
    {
        Value v = b.Eval(formula);
        T.True(v.IsNumber && v.Number == expected, $"{formula}: expected {expected:R}, got {Book.Show(v)}");
        T.True(b.Usable("Z100") == usable, $"{formula}: {(usable ? "may be used" : "is for viewing only")}");
    }

    static IEnumerable<double[]> InEveryOrder(double[] numbers)
    {
        if (numbers.Length == 1) { yield return numbers; yield break; }
        for (int i = 0; i < numbers.Length; i++)
            foreach (double[] rest in InEveryOrder([.. numbers[..i], .. numbers[(i + 1)..]])) yield return [numbers[i], .. rest];
    }

    static void Orders()
    {
        T.Covers("SUM AVERAGE AVERAGEA AVERAGEIF SUBTOTAL AGGREGATE SUMIF SUMPRODUCT MMULT TREND");
        // Their total is -0.5. Added one after another, with the lost figures kept in a second number, 1E+33 leaves 0.5 in some orders.
        string[] formulas = ["SUM(A#:F#)", "SUMIF(A#:F#,\"<>x\")", "SUBTOTAL(9,A#:F#)", "AGGREGATE(9,6,A#:F#)", "SUMPRODUCT(A#:F#)", "MMULT(A#:F#,{1;1;1;1;1;1})",
            "AVERAGE(A#:F#)", "AVERAGEA(A#:F#)", "AVERAGEIF(A#:F#,\"<>x\")", "SUBTOTAL(1,A#:F#)", "AGGREGATE(1,6,A#:F#)", "TREND(A#:F#,{1,1,1,1,1,1},1)"];
        foreach (bool kept in new[] { false, true })
        {
            RangeCache.KeepAlways(kept);
            try
            {
                var b = new Book();
                int row = 0;
                foreach (double[] order in InEveryOrder([1e33, 1e16, -1, -1e16, -1e33, 0.5]))
                {
                    for (int c = 0; c < 6; c++) b.S.SetNumber(row, c, order[c]);
                    for (int f = 0; f < formulas.Length; f++)
                        b.S.SetFormula(row, 10 + f, "=" + formulas[f].Replace("#", (row + 1).ToString(CultureInfo.InvariantCulture)));
                    row++;
                }
                T.Same(row, 720, "orders");
                b.Calc();
                for (int r = 0; r < row; r++)
                    for (int f = 0; f < formulas.Length; f++)
                    {
                        Value v = b.S.GetValue(r, 10 + f);
                        double expected = f < 6 ? -0.5 : -0.5 / 6;
                        if (!v.IsNumber || v.Number != expected || !b.S.IsUsable(r, 10 + f)) T.True(false, $"order {r + 1}, {formulas[f]}: expected {expected:R}, got {Book.Show(v)}");
                    }
                T.True(true, "every order gives the same total and the same mean");
            }
            finally { RangeCache.KeepAlways(false); }
        }
    }

    static void Cancelled()
    {
        T.Covers("SUM AVERAGE SUMX2MY2 SUMXMY2 SUMPRODUCT MMULT HARMEAN PRODUCT SUMSQ DSUM SUMIFS AVERAGEIFS");
        var b = new Book();
        b.Set("A1", 100000001).Set("A2", 100000000).Set("B1", 99999999).Set("B2", -100000000).Set("C1", 100000001).Set("C2", 99999999).Set("D1", 1e8).Set("D2", 1e8);
        Gives(b, "=SUMPRODUCT(A1:A2,B1:B2)", -1); Gives(b, "=MMULT(TRANSPOSE(A1:A2),B1:B2)", -1); Gives(b, "=SUMX2MY2(C1:C2,D1:D2)", 2); Gives(b, "=SUMXMY2(C1:C2,D1:D2)", 2);
        b.IsLogical("=SUMPRODUCT(A1:A2,B1:B2)=0", false); b.IsLogical("=SUMX2MY2(C1:C2,D1:D2)=0", false);
        Gives(b, "=SUM(1E+16,1,-1E+16,1E+14)-1E+14", 1); Gives(b, "=SUM(1E+16,0.1,-0.1,1E-20,-1E+16)", 1e-20);
        // Beyond the largest number on the way, and below the smallest.
        Gives(b, "=AVERAGE(1E+308,1E+308)", 1e308); Gives(b, "=SUM(1E+308,1E+308,-1E+308)", 1e308); b.IsError("=SUM(1E+308,1E+308)", ErrorCode.Num);
        for (int i = 1; i <= 6; i++) b.Set($"E{i}", 3e-308);
        Gives(b, "=HARMEAN(E1:E6)", 3e-308); Gives(b, "=HARMEAN(E1:E6)/E1", 1); Gives(b, "=PRODUCT(1E+200,1E+200,1E-300)", 1e200 * 1e-100);
        b.IsError("=SUMSQ(1E+200,1E-200)", ErrorCode.Num);
    }

    static void Nothing()
    {
        T.Covers("SUM AVERAGE SUMPRODUCT MMULT");
        var b = new Book();
        b.Set("A1", 0.1).Set("A2", 0.2).Set("A3", -0.3);
        // Every number has few decimals, and as decimals they cancel: nothing is the answer, not what the doubles leave.
        foreach (string f in new[] { "=SUM(A1:A3)", "=SUM(0.1,0.2,-0.3)", "=AVERAGE(A1:A3)", "=SUM(A3,A1:A2)", "=SUM(A1:A3)+0" }) Gives(b, f, 0);
        // So it is where Excel's last addition does not lead to its own 0, and in every function that adds: Excel gives 5.55E-17 and 2.78E-17.
        b.Set("C1", 0.1).Set("C2", 0.2).Set("C3", -0.3).Set("C4", 0);
        foreach (string f in new[] { "=SUM(C1:C4)", "=SUM(C2:C4,C1)", "=SUMIF(C1:C4,\"<9\")", "=SUMPRODUCT(C1:C4,{1;1;1;1})", "=SUMPRODUCT(C1:C4*1)", "=AVERAGEIF(C1:C4,\"<9\")", "=TREND(C1:C4,{1;1;1;1},1)" }) Gives(b, f, 0);
        // Thirds are not decimals. Whether their total is nothing cannot be told from the numbers as they are held, in whatever order.
        b.F("B1", "=1/3").F("B2", "=1/3").F("B3", "=1/3").Set("B4", -1);
        Gives(b, "=SUM(B1:B4)", 0, usable: false); Gives(b, "=AVERAGE(B1:B4)", 0, usable: false); Gives(b, "=SUM(B4,B1:B3)", 0, usable: false); Gives(b, "=SUMIF(B1:B4,\"<9\")", 0, usable: false);
        Gives(b, "=SUMPRODUCT(B1:B4,{1;1;1;1})", 0, usable: false); Gives(b, "=SUM(B1:B3)", 1); Gives(b, "=SUM(B1:B4,1E-12)", 9.999444888487687e-13);
        // Where the decimals leave something that is it, once and exactly: the doubles leave 3.8E-17 of the first.
        Gives(b, "=SUM(0.1,0.2,-0.3,1E-17)", 1e-17); Gives(b, "=SUMPRODUCT({-2025.26;2025.26;3E-13},{1;-1;1},{-2025.26;2025.26;3E-13})", 9e-26);
        // Numbers of sixteen and seventeen figures were not typed. What they come to may be nothing or what their last figures leave: that is not told.
        b.Set("H1", 15.97999999999999).Set("H2", -13.220000000000006).Set("H3", 8.879999999999995).Set("H4", -7.1200000000000045).Set("H5", -4.52000000000001);
        Gives(b, "=SUM(H1:H5)", 0, usable: false); Gives(b, "=AVERAGE(H1:H5)", 0, usable: false); Gives(b, "=SUM(H5,H1:H4)", 0, usable: false);
        // A number and the same with the other sign leave nothing, whatever it is.
        Gives(b, "=SUM(B1,-B1)", 0); Gives(b, "=SUM(B1,1E-20,-B1)", 1e-20); Gives(b, "=SUMPRODUCT(B1:B2,B2:B3,{1;-1})", 0);
        // In a matrix product each such element is its exact total, and the product stays for use.
        b.F("D1", "=MMULT(TRANSPOSE(B1:B4),{1,1;1,2;1,1;1,1})");
        b.Calc();
        T.True(b.Usable("D1"), "a matrix product is for use");
    }

    static void Lost()
    {
        T.Covers("SUM IF");
        var b = new Book();
        b.Set("A1", 1e16).Set("A2", 1).Set("A3", -1e16);
        b.Saved("B1", "=SUM(A1:A3)", Value.Num(0)).Saved("B2", "=B1=0", Value.Bool(true)).Saved("B3", "=IF(B1=0,\"none\",\"some\")", Value.Str("none")).Saved("B4", "=A2*2", Value.Num(2));
        T.True(b.W.VerifySaved().Count > 0, "the difference is told");
        foreach (string cell in new[] { "B1", "B2", "B3" }) T.True(!b.Usable(cell), $"{cell} may not be used");
        T.True(b.State("B1").Held && b.Usable("B4"), "the total is held, and its neighbour is not");
        // The same where 1E+14 hides the loss from a comparison of the first figures.
        var c = new Book();
        c.Set("A1", 1e16).Set("A2", 1).Set("A3", -1e16).Set("A4", 1e14);
        c.Saved("B1", "=SUM(A1:A4)", Value.Num(1e14)).Saved("B2", "=B1-A4", Value.Num(0)).Saved("B3", "=SUM(A1:A4)-1E14", Value.Num(0));
        c.W.VerifySaved();
        foreach (string cell in new[] { "B1", "B2", "B3" }) T.True(!c.Usable(cell), $"{cell} may not be used: a whole unit was lost");
        var d = new Book();
        d.Set("A1", 100000001).Set("A2", 100000000).Set("B1", 99999999).Set("B2", -100000000);
        d.Saved("C1", "=SUMPRODUCT(A1:A2,B1:B2)", Value.Num(0)).Saved("C2", "=C1=0", Value.Bool(true));
        d.W.VerifySaved();
        T.True(!d.Usable("C1") && !d.Usable("C2"), "a sum of products that lost its answer is held");
    }

    static void LastFiguresAlone()
    {
        T.Covers("SUM AVERAGE SUMPRODUCT");
        // A ledger that balances: added in order, the pence leave 1E-10 or so where the exact total of the doubles is 1E-13.
        var random = new Random(43);
        var b = new Book();
        double inOrder = 0, products = 0;
        long pence = 0;
        for (int r = 0; r < 1000; r++)
        {
            long amount = r == 999 ? -pence : random.Next(-5000000, 5000001);
            pence += amount;
            double x = amount / 100.0;
            b.S.SetNumber(r, 0, x);
            inOrder += x; products += x * 1.2;
        }
        T.True(inOrder != 0 && products != 0, "adding in order leaves something");
        b.Saved("C1", "=SUM(A1:A1000)", Value.Num(inOrder)).Saved("C2", "=SUMPRODUCT(A1:A1000*1.2)", Value.Num(products)).Saved("C3", "=C1/1000", Value.Num(inOrder / 1000));
        // The distances from a mean: their total is nothing but rounding, whoever adds them.
        // The mean of the plain total is another number here than the mean, and so are the distances from it.
        double total = 0, distances = 0;
        var values = new double[200];
        do { for (int r = 0; r < 200; r++) values[r] = random.Next(100, 1000) / 7.0; total = values.Aggregate(0.0, (a, x) => a + x); }
        while (total / 200 == Exactly.Mean(values));
        for (int r = 0; r < 200; r++) b.S.SetNumber(r, 4, values[r]);
        for (int r = 0; r < 200; r++)
        {
            double distance = values[r] - total / 200;
            distances += distance;
            b.Saved($"F{r + 1}", $"=E{r + 1}-AVERAGE(E$1:E$200)", Value.Num(distance));
        }
        b.Saved("G1", "=SUM(F1:F200)", Value.Num(distances));
        b.W.VerifySaved();
        foreach (string cell in new[] { "C1", "C2", "C3", "G1" }) T.True(!b.State(cell).Held, $"{cell}: {Book.Show(b.V(cell))} is the saved answer, rounded otherwise");
    }

    static void Lists()
    {
        T.Covers("SUM SUMIF AVERAGE SUMPRODUCT MMULT SUMSQ SUMXMY2 SUMX2MY2 SUMX2PY2 SUBTOTAL");
        var random = new Random(20261230);
        for (int round = 0; round < 60; round++)
        {
            RangeCache.KeepAlways(round % 2 == 1);
            try
            {
                var b = new Book();
                int n = random.Next(2, 9), spread = random.Next(4) switch { 0 => 2, 1 => 16, 2 => 60, _ => 140 };
                double[] x = new double[n], y = new double[n];
                double Next() { double v = random.Next(-9999, 10000); return random.Next(3) switch { 0 => v, 1 => v * Math.Pow(10, random.Next(-spread, spread)), _ => v / 100 }; }
                for (int i = 0; i < n; i++) { x[i] = i > 0 && random.Next(3) == 0 ? -x[random.Next(i)] : Next(); y[i] = Next(); b.S.SetNumber(i, 0, x[i]); b.S.SetNumber(i, 1, y[i]); }
                (string Formula, double Exact)[] asked =
                [
                    ($"SUM(A1:A{n})", Exactly.Sum(x)), ($"SUM(A1:A{n - 1},A{n})", Exactly.Sum(x)), ($"SUMIF(A1:A{n},\"<>x\")", Exactly.Sum(x)), ($"SUBTOTAL(9,A1:A{n})", Exactly.Sum(x)),
                    ($"AVERAGE(A1:A{n})", Exactly.Mean(x)), ($"AVERAGEIF(A1:A{n},\"<>x\")", Exactly.Mean(x)), ($"SUMPRODUCT(A1:A{n},B1:B{n})", Exactly.Products(x.Zip(y))),
                    ($"MMULT(TRANSPOSE(A1:A{n}),B1:B{n})", Exactly.Products(x.Zip(y))), ($"SUMSQ(A1:A{n})", Exactly.Products(x.Zip(x))),
                    ($"SUMX2MY2(A1:A{n},B1:B{n})", Exactly.Products(x.Zip(x).Concat(y.Select(v => (-v, v))))), ($"SUMX2PY2(A1:A{n},B1:B{n})", Exactly.Products(x.Zip(x).Concat(y.Zip(y)))),
                    ($"SUMXMY2(A1:A{n},B1:B{n})", Exactly.Products(x.Zip(x).Concat(y.Zip(y)).Concat(x.Zip(y).Select(p => (-2 * p.First, p.Second))))),
                ];
                for (int k = 0; k < asked.Length; k++) b.S.SetFormula(k, 5, "=" + asked[k].Formula);
                b.Calc();
                for (int k = 0; k < asked.Length; k++)
                {
                    Value v = b.S.GetValue(k, 5);
                    double exact = asked[k].Exact;
                    if (!double.IsFinite(exact)) { T.True(v.IsError, $"{asked[k].Formula} is beyond the largest number"); continue; }
                    // Nothing is also right where adding in order gives it: as decimals the numbers cancel, or nobody can tell (then for viewing only).
                    bool nothing = v.IsNumber && v.Number == 0 && Math.Abs(exact) < 1e-13 * Math.Max(x.Max(Math.Abs), 1) * Math.Max(y.Max(Math.Abs), 1);
                    T.True(v.IsNumber && (v.Number == exact || nothing), $"={asked[k].Formula}: expected {exact:R}, got {Book.Show(v)}; the lists {string.Join(" ", x.Select(q => q.ToString("R", CultureInfo.InvariantCulture)))} and {string.Join(" ", y.Select(q => q.ToString("R", CultureInfo.InvariantCulture)))}");
                    if (v.Number == exact) T.True(b.S.IsUsable(k, 5) || exact == 0, $"={asked[k].Formula} may be used");
                }
            }
            finally { RangeCache.KeepAlways(false); }
        }
    }
}
