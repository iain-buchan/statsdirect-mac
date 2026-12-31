using System.Numerics;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>Functions that add parts which they have worked out first: payments at interest, power series and ERF between two limits.</summary>
static class MoneyTests
{
    public static void All()
    {
        T.Run("payments, power series and ERF whose parts nearly cancel out", Cancelled);
        T.Run("a saved payment or power series that lost its answer is held, and one rounded otherwise is not", Saved);
        T.Run("payments and power series against exact fractions", Fractions);
    }

    /// <summary>The numbers expected here were worked out in arithmetic of 90 figures.</summary>
    static void Cancelled()
    {
        T.Covers("NPV XNPV FV PV PMT IPMT PPMT SERIESSUM ERF");
        var b = new Book();
        b.Set("A1", -100).Set("A2", 230).Set("A3", -132).Set("B1", 44197).Set("B2", 44562).Set("B3", 44927).Set("B4", 44570).Set("C1", 1e16).Set("C2", -2e8).Set("C3", 1);
        void Is(string formula, double expected, bool usable = true, double within = 0)
        {
            var v = b.Eval(formula);
            T.True(v.IsNumber && Math.Abs(v.Number - expected) <= within * Math.Abs(expected) && b.Usable("Z100") == usable,
                $"{formula}: wanted {expected:R}{(usable ? "" : ", for viewing only")}, found {Book.Show(v)}{(b.Usable("Z100") ? "" : ", for viewing only")}");
        }
        // The rate is one of 10 in 100, and -100, 230 and -132 are worth nothing at it.
        Is("=NPV(0.1,A1:A3)", 0); Is("=NPV(0.1,-100,230,-132)", 0); Is("=XNPV(0.1,A1:A3,B1:B3)", 0);
        // Excel's adding leaves a rest there, above or below 0: what hangs on it is for viewing only.
        Is("=IF(NPV(0.1,A1:A3)>=0,1,2)", 1, usable: false); Is("=IF(ROUND(NPV(0.1,A1:A3),9)>=0,1,2)", 1);
        // Between two whole years there is no exact power: then next to nothing is for viewing only.
        b.F("D1", "=XNPV(0.1,A1:A2,E1:E2)").Set("E1", 44197).Set("E2", 44570).F("A9", "=-A1*1.1^(373/365)");
        b.F("D2", "=XNPV(0.1,HSTACK(A1,A9),HSTACK(E1,E2))").Calc();
        T.True(b.Usable("D1") && !b.Usable("D2"), "XNPV of a year and eight days: for use, but not where next to nothing is left");
        Is("=SERIESSUM(100000001,0,1,C1:C3)", 1); Is("=SERIESSUM(0.1,1,1,{1,-10})", 0); Is("=SERIESSUM(0.1,-1,1,{1,-100,900})", 0); Is("=SERIESSUM(4,0.5,1,{4,-1})", 0);
        Is("=FV(0.1,2,100,-173.553719008264)", -5.6e-13); Is("=FV(0,12,-100,1200)", 0); Is("=FV(0,3,0.1,-0.3)", 0); Is("=PV(0.1,20,17.4596247793,-1000)", -5.75024035402306e-08, within: 1e-15);
        Is("=PMT(0.1,10,1000,-2593.7424601)", 0); Is("=PMT(0.1,10,1000,-2593.7424)", -3.7709982324389476e-6, within: 1e-15);
        Is("=PPMT(0.1,1,10,123456789.01,-123456789)", -0.00062745394882511606, within: 1e-14);
        // A distant amount is worth next to nothing now: 1 less nearly 1 had lost its figures.
        Is("=PV(0.1,360,0,-1E17)", 125.49699967849838, within: 1e-13); Is("=PV(0.1,240,0,-1E12)", 116.34709979625103, within: 1e-13);
        Is("=IPMT(0.1,20,360,1000,-1E17)", -164.20312357556892, within: 1e-13); Is("=FV(-0.5,60,0,-1E17)", 0.086736173798840355, within: 1e-13);
        Is("=ERF(1,1.0000000001)", 4.1510753172523227e-11, within: 1e-13); Is("=ERF(0.5,0.50000001)", 8.7878257895720282e-9, within: 1e-13);
        Is("=ERF(-2,-1.9999999)", 2.0666989499556387e-9, within: 1e-13); Is("=ERF(3.000001,3)", -1.3925263420784551e-10, within: 1e-13);
        Is("=ERF(0,1E-12)", 1.1283791670955126e-12, within: 1e-13); Is("=ERF(-0.0000001,0.0000001)", 2.2567583341910176e-7, within: 1e-13);
        Is("=ERF(5,5.0001)", 1.5663033656676548e-15, within: 1e-13); Is("=ERF(6,6.5)", 2.1481315229227707e-17, within: 1e-13); Is("=ERF(0.1,0.9)", 0.68444529640454721, within: 1e-14);
        Is("=ERF(2,2)", 0);
    }

    static void Saved()
    {
        T.Covers("NPV SERIESSUM FV");
        var b = new Book();
        b.Set("A1", -100).Set("A2", 230).Set("A3", -132).Set("B1", 1e16).Set("B2", -2e8).Set("B3", 1);
        b.Saved("C1", "=NPV(0.1,A1:A3)", Value.Num(-1.4210854715202004e-14)).Saved("C2", "=FV(0.1,2,100,-173.553719008264)", Value.Num(-5.4001247917767614e-13));
        b.Saved("D1", "=SERIESSUM(100000001,0,1,B1:B3)", Value.Num(0)).Saved("D2", "=D1=0", Value.Bool(true)).Saved("D3", "=NPV(0.1,A1:A2)", Value.Num(100));
        b.W.VerifySaved();
        T.True(!b.State("C1").Held && b.Usable("C1") && b.V("C1").Number == 0 && !b.State("C2").Held && b.Usable("C2"), "what Excel's rounding leaves of nothing is the saved answer");
        T.True(b.State("D1").Held && !b.Usable("D1") && !b.Usable("D2") && b.State("D3").Held, "0 in place of 1, and 100 in place of 99, are other answers");
    }

    /// <summary>A quotient of two whole numbers of any length.</summary>
    readonly record struct Share(BigInteger Over, BigInteger Under)
    {
        public static Share Of(long over, long under = 1) => new(over, under);
        public static Share operator +(Share a, Share b) => new(a.Over * b.Under + b.Over * a.Under, a.Under * b.Under);
        public static Share operator -(Share a) => new(-a.Over, a.Under);
        public static Share operator -(Share a, Share b) => a + -b;
        public static Share operator *(Share a, Share b) => new(a.Over * b.Over, a.Under * b.Under);
        public static Share operator /(Share a, Share b) => new(a.Over * b.Under, a.Under * b.Over);
        public Share Power(int n) => new(BigInteger.Pow(Over, n), BigInteger.Pow(Under, n));
        /// <summary>The nearest number of hundredths.</summary>
        public long Hundredths() => (long)((200 * Over + Under) / (2 * Under));
        /// <summary>How far a number is from this, as a share of this; 0 only from 0.</summary>
        public double From(double x)
        {
            if (Over.IsZero) return x == 0 ? 0 : double.PositiveInfinity;
            BigInteger there = Exactly.Steps(x) * Under, here = Over << 1074, apart = BigInteger.Abs(there - here) * 1_000_000_000_000_000;
            return (double)(apart / BigInteger.Abs(here)) / 1e15;
        }
    }

    static void Fractions()
    {
        T.Covers("NPV FV PV PMT IPMT PPMT SERIESSUM");
        // FORMULA_TEST_MORE=n: n times as many; FORMULA_TEST_SKIP=n: other numbers.
        int more = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_MORE"), out int asked) && asked > 0 ? asked : 1;
        int skip = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_SKIP"), out int left) ? left : 0;
        var random = new Random(47 + skip);
        var b = new Book();
        var expected = new List<(string Cell, Share Answer)>();
        Share one = Share.Of(1);
        for (int i = 0; i < 60 * more; i++)
        {
            // An amount that nearly takes the others away, in every second worksheet: the hundredth nearest to all that they come to, of up
            // to fifteen figures, for a typed number has no more.
            bool near = random.Next(2) == 0, early = random.Next(2) == 0;
            long basis = random.Next(1, 3000);
            int n = random.Next(1, 61);
            Share rate = Share.Of(basis, 10000), q = one + rate, grown = q.Power(n), timing = early ? q : one, stream = timing * (grown - one) / rate;
            long Money() => (random.Next(2) == 0 ? 1 : -1) * (long)random.Next(1, 100_000_000);
            long loan = Money(), payment = Money(), end = Money();
            string type = early ? "1" : "0", r = $"{basis}/10000";
            void Ask(string formula, Share answer)
            {
                string cell = $"{(char)('H' + expected.Count % 7)}{expected.Count / 7 + 1}";
                b.F(cell, formula);
                expected.Add((cell, answer));
            }
            string Hundredths(long x) => (x / 100m).ToString(System.Globalization.CultureInfo.InvariantCulture);
            long Taken(Share all) => near && all.Over.Sign * all.Under.Sign != 0 && BigInteger.Abs(all.Over / all.Under) < 9_000_000_000_000 ? all.Hundredths() : Money();
            Share M(long x) => Share.Of(x, 100);
            long pv = Taken(-(M(payment) * stream / grown));
            Ask($"=FV({r},{n},{Hundredths(payment)},{Hundredths(pv)},{type})", -(M(pv) * grown + M(payment) * stream));
            long fv = Taken(-(M(payment) * stream));
            Ask($"=PV({r},{n},{Hundredths(payment)},{Hundredths(fv)},{type})", -(M(fv) + M(payment) * stream) / grown);
            fv = Taken(-(M(loan) * grown));
            Ask($"=PMT({r},{n},{Hundredths(loan)},{Hundredths(fv)},{type})", -(M(loan) * grown + M(fv)) / stream);
            int k = random.Next(1, n + 1);
            Share before = q.Power(k - 1), all = -(M(loan) * grown + M(end)) / stream, interest = early && k == 1 ? Share.Of(0) : rate * (M(loan) * (before - grown) + M(end) * (before - one)) / (grown - one) / timing;
            Ask($"=IPMT({r},{k},{n},{Hundredths(loan)},{Hundredths(end)},{type})", interest);
            Ask($"=PPMT({r},{k},{n},{Hundredths(loan)},{Hundredths(end)},{type})", all - interest);
            int terms = random.Next(2, 7), from = random.Next(-2, 3);
            long[] parts = [.. Enumerable.Range(0, terms).Select(_ => Money())];
            Share worth = Share.Of(0), series = Share.Of(0), x = Share.Of(random.Next(1, 400) * (random.Next(2) == 0 ? 1 : -1), 100);
            for (int j = 0; j < terms - 1; j++) worth += M(parts[j]) / q.Power(j + 1);
            parts[^1] = Taken(-(worth * q.Power(terms)));
            Ask($"=NPV({r},{string.Join(",", parts.Select(Hundredths))})", worth + M(parts[^1]) / q.Power(terms));
            Share At(int power) => power < 0 ? one / x.Power(-power) : x.Power(power);
            for (int j = 0; j < terms - 1; j++) series += M(parts[j]) * At(from + j);
            parts[^1] = Taken(-(series / At(from + terms - 1)));
            Ask($"=SERIESSUM({Hundredths((long)x.Over)},{from},1,{{{string.Join(",", parts.Select(Hundredths))}}})", series + M(parts[^1]) * At(from + terms - 1));
        }
        b.Calc();
        int close = 0;
        double worst = 0;
        foreach (var (cell, answer) in expected)
        {
            var v = b.V(cell);
            double off = v.IsNumber ? answer.From(v.Number) : double.PositiveInfinity;
            if (off == double.PositiveInfinity && v.IsNumber && v.Number == 0 && b.Usable(cell)) off = 1;
            T.True(b.Usable(cell) && off <= 1e-10, $"{cell} {b.S.GetFormula(Book.At(cell).Row, Book.At(cell).Col)}: found {Book.Show(v)}{(b.Usable(cell) ? "" : ", for viewing only")}, out by {off:G3}");
            worst = Math.Max(worst, off);
            if (off < 1e-15) close++;
        }
        T.Note($"{expected.Count} payments and series: {close} right to the last figure, the worst out by {worst:G2}");
    }
}
