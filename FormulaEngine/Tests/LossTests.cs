using System.Globalization;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// What a double cannot hold (fourth review of 1.4.0). An answer that is not 0 and is less than any number is shown as 0, as Excel shows it, and is
/// for viewing only, with all that reads it. A step on the way that leaves the range of a double does not take the answer with it.
/// </summary>
static class LossTests
{
    public static void All()
    {
        T.Run("every function ends for equal numbers, odd ones, text, blanks, ranges and arrays", Ends);
        T.Run("every function ends for several very large numbers at once", EndsForLarge);
        T.Run("an answer that is less than any number is 0 for viewing only", Vanishing);
        T.Run("an answer that is 0 is for use", Nothing);
        T.Run("a number that was lost is told to all that read it", Readers);
        T.Run("steps beyond the range of a double leave the answer as it is", Steps);
        T.Run("payments without interest follow the rule of sums", WithoutInterest);
        T.Run("a zero of an inverse is proved", Zeros);
        T.Run("what is left of nearly equal amounts is that of the numbers as they are written", Remaining);
        T.Run("what may be nothing but the rounding of its parts is for viewing only", Uncertain);
        T.Run("what Excel's rounding leaves of nothing is the saved answer", SavedTraces);
        T.Run("a saved answer is the same but for rounding only within the size of what it was made of", Sizes);
        T.Run("a power of two is told from the number before it", Powers);
        T.Run("a chance too small for a double, times a scale, is the density that it makes", Densities);
        T.Run("what is worked out from a share too small for a double is for viewing only", Shares);
        T.Run("counts past 2^53, shares near 1, and elements of arrays that no double holds", Unnoticed);
        T.Run("a rate is for use where its payments settle it", Settled);
    }

    static void Is(Book b, string formula, double expected, bool usable = true, double within = 0)
    {
        var v = b.Eval(formula);
        T.True(v.IsNumber && Math.Abs(v.Number - expected) <= within * Math.Abs(expected) && b.Usable("Z100") == usable,
            $"{formula}: wanted {expected:R}{(usable ? "" : ", for viewing only")}, found {Book.Show(v)}{(b.Usable("Z100") ? "" : ", for viewing only")}");
    }

    /// <summary>ERF(0,0) called itself without end, and the program was gone (finding 1): the sweep asks every function for such cases.</summary>
    static void Ends()
    {
        T.Covers("ERF ERF.PRECISE");
        var b = new Book();
        b.Set("A1", 0).Set("A2", 0).Set("B1", 1).Set("B2", 2).Set("C1", "x");
        Is(b, "=ERF(0,0)", 0); Is(b, "=ERF(A1,A2)", 0); Is(b, "=ERF(1,1)", 0); Is(b, "=ERF(-3,-3)", 0); Is(b, "=ERF(1E-300,1E-300)", 0); Is(b, "=ERF(-0,0)", 0); Is(b, "=ERF(0)", 0);
        Is(b, "=ERF(-1,1)", 1.6854015858994302, within: 1e-15); Is(b, "=ERF(1,-1)", -1.6854015858994302, within: 1e-15);
        string[] odd = ["0", "1", "-1", "0.5", "2", "1E300", "1E-300", "\"\"", "\"x\"", "TRUE", "", "D9", "A1:B2", "{1,2;3,4}", "#N/A"];
        int asked = 0;
        foreach (var (name, _) in FunctionTable.All)
        {
            var def = FunctionTable.Find(name);
            if (def == null) continue;
            for (int n = Math.Max(def.MinArgs, 1); n <= Math.Min(def.MaxArgs, 6); n++)
            {
                foreach (string x in odd) b.Eval($"={name}({string.Join(",", Enumerable.Repeat(x, n))})");
                if (n == 1) continue;
                foreach (string x in odd.AsSpan(0, 7))
                    foreach (string y in odd.AsSpan(0, 7)) b.Eval($"={name}({x},{string.Join(",", Enumerable.Repeat(y, n - 1))})");
                asked += odd.Length + 49;
            }
        }
        T.Note($"{asked} formulas ended.");
    }

    /// <summary>
    /// From 2^53 on a double and the next whole number are the same, and a count of periods from one to the other did not end:
    /// CUMIPMT(1,1E16,4,1E16,1E16,0). So two or more number arguments of every function are made that large at once, and the
    /// others are those of the list of numbers.
    /// </summary>
    static void EndsForLarge()
    {
        T.Covers("CUMIPMT CUMPRINC");
        var b = new Book();
        b.Set("A1", 9007199254740991).Set("A2", 9007199254740992);
        foreach (string f in (string[])["CUMIPMT(1,1E16,4,1E16,1E16,0)", "CUMPRINC(1,1E16,4,1E16,1E16,0)", "CUMIPMT(0.0075,1E300,125000,1E300,1E300,1)", "CUMPRINC(0.0075,1E17,125000,1,1E17,0)", "CUMIPMT(0.01,1E16,125000,A2,A2,0)", "CUMPRINC(0.01,1E16,125000,A2,A2,1)"])
        {
            b.Eval("=" + f);
            T.True(!b.Usable("Z100"), f + " is for viewing only");
        }
        // The last period that can be told from the one after it, and the first few of very many: 1250 a period, which are all interest.
        Is(b, "=CUMIPMT(0.01,A1,125000,A1,A1,0)", -1250 / 101.0, within: 1e-14); Is(b, "=CUMPRINC(0.01,A1,125000,A1,A1,0)", -125000 / 101.0, within: 1e-14); Is(b, "=CUMIPMT(0.01,1E16,125000,1,3,0)", -3750, within: 1e-15);
        var known = new Dictionary<(string, int), (string[] Args, List<int> Places)>();
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "excel-numbers.txt")))
        {
            if (line.StartsWith('#')) continue;
            string[] parts = line.Split('\t');
            string at = Array.Find(parts, p => p.Contains('~')) ?? "";
            if (at.Length == 0)
            {
                if (parts.Length < 2 || !char.IsAsciiDigit(parts[0][^1])) continue;
                if (double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)) b.Set(parts[0], x);
                else if (parts[1] is "TRUE" or "FALSE") b.Set(parts[0], parts[1] == "TRUE");
                else b.Set(parts[0], parts[1].Trim('"'));
                continue;
            }
            int open = at.IndexOf('(');
            if (open < 1 || !at[..open].All(c => char.IsAsciiLetterOrDigit(c) || c == '.')) continue;
            string[] args = Arguments(at[(open + 1)..^1]);
            int place = Array.IndexOf(args, "~");
            if (place < 0) continue;
            if (!known.TryGetValue((at[..open], args.Length), out var one)) known.Add((at[..open], args.Length), one = ((string[])args.Clone(), []));
            if (!one.Places.Contains(place)) one.Places.Add(place);
            for (int i = 0; i < args.Length; i++) if (one.Args[i] == "~") one.Args[i] = args[i];
        }
        int asked = 0;
        foreach (var ((name, _), (args, places)) in known)
            for (int some = 3; some < 1 << places.Count; some++)
            {
                if (int.PopCount(some) is < 2 or > 4) continue;
                foreach (string large in (string[])["9007199254740990", "1E16", "1E17", "1E300"])
                {
                    var given = args.Select(a => a == "~" ? "1" : a).ToArray();
                    for (int i = 0; i < places.Count; i++) if ((some >> i & 1) != 0) given[places[i]] = large;
                    b.Eval($"={name}({string.Join(",", given)})"); asked++;
                }
            }
        T.True(asked > 9_000, $"{asked} formulas were asked");
        T.Note($"{asked} formulas ended.");
    }

    /// <summary>What stands between the brackets of a call, in its arguments.</summary>
    static string[] Arguments(string text)
    {
        var parts = new List<string>();
        int depth = 0, from = 0;
        bool quoted = false;
        for (int i = 0; i <= text.Length; i++)
        {
            char c = i < text.Length ? text[i] : ',';
            if (c == '"') quoted = !quoted;
            if (quoted) continue;
            if (c is '(' or '{') depth++;
            else if (c is ')' or '}') depth--;
            else if (c == ',' && depth == 0) { parts.Add(text[from..i]); from = i + 1; }
        }
        return [.. parts];
    }

    /// <summary>
    /// The difference of two amounts that are nearly equal has few figures left as doubles: 1000 less 999.999999 is 9.99999997475E-07 there. The
    /// expected answers are those of exact arithmetic on the numbers as they are written.
    /// </summary>
    static void Remaining()
    {
        T.Covers("SLN SYD DB DDB VDB AMORLINC AMORDEGRC DISC INTRATE YIELDDISC TBILLYIELD TBILLEQ YIELDMAT YIELD CONVERT IRR XIRR RATE MIRR PERCENTRANK.INC PERCENTRANK.EXC BETA.INV NORM.INV EFFECT NOMINAL " +
                 "DOLLARFR DOLLARDE PV PMT WEIBULL.DIST");
        var b = new Book();
        b.Set("A1", -100).Set("A2", 50).Set("A3", 50).Set("B1", 40000).Set("B2", 40365).Set("B3", 40730);
        const double last = 4e-16;
        Is(b, "=SLN(1000,999.999999,4)", 2.5e-7, within: last); Is(b, "=SLN(0.3,0.3,4)", 0); Is(b, "=SLN(30000,7500,10)", 2250);
        Is(b, "=SYD(1000,1000.000001,3,1)", -5e-7, within: last); Is(b, "=SYD(1000000,999999.999,7,3)", 0.001 * 5 / 28, within: last); Is(b, "=SYD(30000,7500,10,1)", 4090.909090909091, within: last);
        Is(b, "=DB(0.1,0,5,1)", 0.1); Is(b, "=DB(0.1,0,5,2)", 0); Is(b, "=DB(0.1,0,5,2,6)", 0.05, within: last); Is(b, "=DB(1000000,100000,6,1,7)", 186083.33333333334, within: last);
        // A fifth of 1000 a year, down to what is left after so many years.
        foreach (string f in (string[])["DDB(1000,512,10,4,2)", "DDB(1000,640,10,3,2)", "DDB(1000,409.6,10,5,2)", "DDB(1000,327.68,10,6,2)", "VDB(1000,512,10,3,4,2,TRUE)", "VDB(1000,800,10,1,2)", "VDB(2400,2400,10,0,1)"]) Is(b, "=" + f, 0);
        Is(b, "=DDB(1000,512,10,3,2)", 128, within: 1e-15); Is(b, "=DDB(1000,512.000001,10,3,2)", 127.999999, within: 1e-15); Is(b, "=DDB(1000,799.999999,10,2,2)", 1e-6, within: last);
        // A tenth of the cost each year from the 219th day of the first: after nine full years and a part nothing is left.
        Is(b, "=AMORLINC(1000.1,40000,40219,0,9,0.1,3)", 100.01, within: last); Is(b, "=AMORLINC(1000.1,40000,40219,0,10,0.1,3)", 40.004, within: 1e-13); Is(b, "=AMORLINC(1000.1,40000,40219,0,11,0.1,3)", 0);
        Is(b, "=AMORLINC(0.3,40000,40146,0.147,5,0.15,3)", 0); Is(b, "=AMORLINC(1000,40000,40365,999.999999,0,0.1,3)", 1e-6, within: last); Is(b, "=AMORLINC(2400,39679,39813,300,1,0.15,1)", 360);
        Is(b, "=AMORDEGRC(2400,39679,39813,300,1,0.15,1)", 776); Is(b, "=AMORDEGRC(1000,40000,40365,0,1,0.2,3)", 240); Is(b, "=AMORDEGRC(1000,40000,40365,0,40,0.2,3)", 0);
        Is(b, "=DISC(39493,39858,99.99999,100,3)", 1e-7, within: last); Is(b, "=INTRATE(39493,39858,1000000,1000000.01,3)", 1e-8, within: last); Is(b, "=YIELDDISC(39493,39858,99.99999,100,3)", 1.00000010000001e-7, within: last);
        Is(b, "=TBILLYIELD(39538,39718,99.99999)", 2.00000020000002e-7, within: last); Is(b, "=TBILLYIELD(39538,39718,100)", 0); Is(b, "=YIELDMAT(39522,39887,39394,0,99.99999,3)", 1.00000010000001e-7, within: last);
        Is(b, "=YIELDMAT(39522,39755,39394,0,100,0)", 0); Is(b, "=TBILLEQ(39538,39800,0.0000000001)", 1.0138888889471341e-10, within: 1e-13);
        // One coupon left: 103 paid for 100 and a coupon of 3 yield nothing, on a day when none has run up.
        Is(b, "=YIELD(39493,39600,0,100,100,2,0)", 0); Is(b, "=YIELD(DATE(2008,5,15),DATE(2008,11,15),0.06,103,100,2,0)", 0); Is(b, "=YIELD(DATE(2008,5,15),DATE(2008,11,15),0.06,102.9999,100,2,0)", 0.0002 / 102.9999, within: 1e-14);
        // Two coupons left and none to be paid: 2((redemption / price)^(1 / (1 + 110/180)) - 1), also where most is lost and Excel's search ends without an answer.
        foreach (var (redemption, yield) in new (string, double)[] { ("8", -1.56957805101543656), ("50", -0.657578487391092198), ("99.5", 0.0577088059954469126), ("200", 1.17381283141418324) })
            Is(b, $"=YIELD(DATE(2011,1,25),DATE(2011,11,15),0,95.04287,{redemption},2,0)", yield, usable: redemption != "8", within: 1e-13);
        // -218.52 degrees of Réaumur are absolute nothing, and so are the others.
        Is(b, """=CONVERT(-218.52,"Reau","K")""", 0); Is(b, """=CONVERT(-459.67,"F","K")""", 0); Is(b, """=CONVERT(-273.15,"C","Rank")""", 0); Is(b, """=CONVERT(-17.7777777777778,"C","F")""", -4e-14, within: last);
        Is(b, """=CONVERT(68,"F","C")""", 20); Is(b, """=CONVERT(37,"C","F")""", 98.6); Is(b, """=CONVERT(-40,"F","C")""", -40); Is(b, """=CONVERT(80,"Reau","F")""", 212); Is(b, """=CONVERT(0.1,"C","K")""", 273.25);
        // A rate that is nothing, which a search by steps only comes near.
        Is(b, "=IRR(A1:A3)", 0); Is(b, "=IRR({-100,50,50},-0.4)", 0); Is(b, "=XIRR(A1:A3,B1:B3)", 0); Is(b, "=RATE(10,-100,1000)", 0); Is(b, "=RATE(12,-100,1100,100)", 0); Is(b, "=MIRR(A1:A3,0,0)", 0);
        Is(b, "=PERCENTRANK.INC({0,1,2,3},1.5)", 0.5); Is(b, "=PERCENTRANK.INC({1,2,3,4,5,6,7,8,9,10},4)", 0.333); Is(b, "=PERCENTRANK.EXC({1,2,3,6,6,6,7,8,9},7)", 0.7);
        Is(b, "=BETA.INV(0.5,2,2,-1,1)", 0); Is(b, "=BETA.INV(0.5,1E-15,1E-15)", 0.5); Is(b, "=NORM.INV(0.5,0,1)", 0); Is(b, "=NORM.INV(0.5,3,1)", 3);
        // Parts and powers that are less than any number, or larger.
        Is(b, "=EFFECT(1E-100,1.7E308)", 1e-100); Is(b, "=NOMINAL(1E-20,1E300)", 1e-20); Is(b, "=EFFECT(0.0525,4)", 0.053542667370758054, within: 1e-15); Is(b, "=NOMINAL(0.053543,4)", 0.05250031986835586, within: 1e-15);
        Is(b, "=PV(1E-300,1E-200,500,0,0)", -5e-198, within: last); Is(b, "=PMT(1E-300,1E-20,10000,500,1)", -1.05e24, within: last); Is(b, "=WEIBULL.DIST(1E300,0.001,1E-300,TRUE)", 0.98133437543848112, within: 1e-12);
        Is(b, "=WEIBULL.DIST(105,20,100,TRUE)", 0.92958139006927689, within: 1e-15);
    }

    static void Uncertain()
    {
        T.Covers("NORM.INV BETA.INV IRR XIRR RATE VDB CONVERT PRICEDISC RECEIVED TBILLPRICE FV PV PMT NPER NPV FVSCHEDULE MOD CEILING PERCENTRANK.INC GAMMA.INV GAMMA.DIST BETA.DIST POISSON.DIST BINOM.DIST BINOM.INV BINOM.DIST.RANGE NEGBINOM.DIST");
        var b = new Book();
        b.Set("A1", -100).Set("A2", 50).Set("A3", 50.00000000001).Set("B1", 40000).Set("B2", 40365).Set("B3", 40730);
        string[] shown =
        [
            // Next to nothing beside its parts.
            "NORM.INV(0.158655253931457,1,1)", "BETA.INV(0.25,1,1,-1,3)", "BETA.INV(0.3,2,1E-160,-1E300,1)", "IRR(A1:A3)", "XIRR(A1:A3,B1:B3)", "RATE(10,-100.0000000001,1000)", "VDB(1000.1,512.0512,10,3,4,2)",
            "PRICEDISC(39493,39858,0.9999999999,100,3)", "RECEIVED(39493,39858,1000,0.9999999999,3)", "TBILLPRICE(39538,39718,1.9999999999)",
            // All but a trace of the amount taken in a period: the rate has lost the figures that it has as it is written.
            "FV(-0.9999999999,1,0,-1)", "PV(-0.9999999999,2,0,-1)", "PMT(-0.9999999999,2,1000)", "NPER(-0.9999999999,-1,2,1)", "NPV(-0.9999999999,1,2)", "FVSCHEDULE(100,{-0.9999999999})",
            // A part of a step that is less than any number, and a remainder that is a hair less than the divisor.
            "CEILING(1E-200,1.7E308)", "MOD(-1E-300,1)", "MOD(1E-300,-1E160)",
            // 0.3 as it is written, and 0.299 to Excel.
            "PERCENTRANK.INC({1000008.4,1000011.9},1000009.45)",
            // Shapes, means and counts above ten thousand million.
            "GAMMA.INV(0.3,1E30,1)", "GAMMA.DIST(1E12,1E12,1,TRUE)", "BETA.DIST(0.5,1E12,1E12,TRUE)", "BETA.INV(0.3,1E100,1E100)", "POISSON.DIST(100000000000,1E11,TRUE)", "BINOM.DIST(50000000000,1E11,0.5,TRUE)",
            "NEGBINOM.DIST(100000000000,100000000000,0.5,TRUE)",
        ];
        foreach (string f in shown)
        {
            b.Eval("=" + f);
            T.True(!b.Usable("Z100"), f + " is for viewing only");
            b.Eval($"=IFERROR(IF({f}>5,1,2),3)");
            T.True(!b.Usable("Z100"), f + " is so for all that reads it");
        }
        foreach (string f in (string[])["NORM.INV(0.16,1,1)", "BETA.INV(0.26,1,1,-1,3)", "IRR({-100,60,60})", "RATE(48,-200,8000)", "PRICEDISC(39493,39858,0.9,100,3)", "FV(-0.99,1,0,-1)", "CEILING(1E-200,1)", "MOD(-0.5,1)",
            "PERCENTRANK.INC({1000008,1000012},1000009)", "GAMMA.DIST(1E9,1E9,1,TRUE)", "BETA.DIST(0.5,1E9,1E9,TRUE)", "POISSON.DIST(1000000000,1E9,TRUE)", "BINOM.DIST(500000000,1E9,0.5,TRUE)"])
        {
            b.Eval("=" + f);
            T.True(b.Usable("Z100"), f + " is for use");
        }
    }

    /// <summary>A workbook of Excel's holds the traces that its steps leave, and opens with the exact answers in their place.</summary>
    static void SavedTraces()
    {
        T.Covers("PERCENTILE SLN SYD DDB CONVERT IRR RATE DISC");
        var b = new Book();
        for (int i = 0; i < 101; i++) b.S.SetNumber(i, 0, i - 29);
        b.Set("B1", -100).Set("B2", 50).Set("B3", 50);
        (string At, string Formula, double Saved)[] traces =
        [
            ("D1", "=PERCENTILE(A1:A101,0.29)", -3.5527136788005009e-15), ("D2", "=DDB(1000,512,10,4,2)", 1.1368683772161603e-13), ("D3", "=IRR(B1:B3)", -2.886801908630332e-12), ("D4", "=RATE(10,-100,1000)", -1.963351707292562e-10),
            ("D5", "=SLN(1000,999.999999,4)", 2.499999993688107e-07), ("D6", """=CONVERT(-218.52,"Reau","K")""", -5.684341886080802e-14), ("D7", "=SYD(1000,1000.000001,3,1)", -4.999999987376214e-7), ("D8", "=DISC(39493,39858,99.99999,100,3)", 1.0000000003174137e-7),
        ];
        foreach (var (at, formula, saved) in traces) b.Saved(at, formula, Value.Num(saved));
        b.Saved("E1", "=SLN(1000,999.999999,4)", Value.Num(2.6e-7)).Saved("E2", "=DDB(1000,512,10,4,2)", Value.Num(1));
        b.W.VerifySaved();
        foreach (var (at, formula, saved) in traces) T.True(!b.State(at).Held && b.Usable(at), $"{formula} saved as {saved:R} is the same answer");
        T.True(b.State("E1").Held && b.State("E2").Held, "another answer is another answer");
    }

    /// <summary>
    /// A payment of 2^1023 in 1024 years is worth 0.5 now, and a saved 0 is another answer, however large the payment is. So is any other
    /// median of 1, 2, 3 and 1E300 than 2.5.
    /// </summary>
    static void Sizes()
    {
        T.Covers("NPV XNPV PERCENTILE PERCENTILE.EXC QUARTILE QUARTILE.EXC TRIMMEAN GEOMEAN HARMEAN SERIESSUM AGGREGATE");
        (string Formula, double Right, double[] Others)[] cases =
        [
            ("=NPV(1,VSTACK(SEQUENCE(1023,1,0,0),2^1023))", 0.5, [0, 0.3, 1]),
            ("=NPV(1,VSTACK(SEQUENCE(900,1,0,0),2^900))*4", 2, [0, 1.9]),
            ("=NPV(1E3,A5,A5)", 0, [1, 1E9]),
            ("=PERCENTILE(A1:A4,0.5)", 2.5, [0, 2, 7]), ("=PERCENTILE.EXC(A1:A4,0.5)", 2.5, [0, 3]), ("=QUARTILE(A1:A4,2)", 2.5, [0, 7]), ("=QUARTILE.EXC(A1:A4,1)", 1.25, [0, 1.2]),
            ("=AGGREGATE(16,6,A1:A4,0.5)", 2.5, [0, 2, 7]), ("=AGGREGATE(17,6,A1:A4,2)", 2.5, [0, 7]), ("=AGGREGATE(18,6,A1:A4,0.5)", 2.5, [0, 7]), ("=AGGREGATE(19,6,A1:A4,1)", 1.25, [0, 1.2]),
            ("=AGGREGATE(12,6,A1:A4)", 2.5, [0, 7]), ("=MEDIAN(A1:A4)", 2.5, [0, 7]),
            ("=TRIMMEAN(B1:B5,0.4)", 7.0 / 3, [0, 2, 9]), ("=GEOMEAN(C1:C2)", 1, [0, 5]), ("=HARMEAN(A1,A4)", 2, [0, 3, 7]),
            ("=SERIESSUM(1E-100,1,1,D1:D2)", 1, [0, 3]),
        ];
        // The same answer in its last figures is no other answer.
        foreach (var (formula, right, others) in cases)
        {
            var b = new Book();
            b.Set("A1", 1).Set("A2", 2).Set("A3", 3).Set("A4", 1E300).Set("A5", 0).Set("B1", 1E300).Set("B2", 1).Set("B3", 2).Set("B4", 4).Set("B5", -1E300).Set("C1", 1E-300).Set("C2", 1E300).Set("D1", 1E100).Set("D2", 1E50);
            b.Saved("F1", formula, Value.Num(right)).Saved("F2", formula, Value.Num(right * (1 + 1e-12)));
            for (int i = 0; i < others.Length; i++) b.Saved($"G{i + 1}", formula, Value.Num(others[i]));
            b.W.VerifySaved();
            T.True(!b.State("F1").Held && !b.State("F2").Held, $"{formula}: {right:R} is accepted");
            for (int i = 0; i < others.Length; i++) T.True(b.State($"G{i + 1}").Held, $"{formula}: {others[i]:R} is another answer than {right:R}");
        }
        // Payments whose worth now cancels out leave the roundings of what each is worth.
        var c = new Book().Set("A1", 0.1).Set("A2", -1000).Set("A3", 1000).Set("A4", 110.00000001);
        double left = c.Eval("=NPV(A1,A2:A4)").Number;
        c.Saved("B1", "=NPV(A1,A2:A4)", Value.Num(left + 2e-13)).Saved("B2", "=NPV(A1,A2:A4)", Value.Num(left + 1e-6));
        c.W.VerifySaved();
        T.True(!c.State("B1").Held && c.State("B2").Held, $"what is left of 909 less 909 and more, {left:R}");
    }

    static void Vanishing()
    {
        T.Covers("PRODUCT EXP POWER SUMSQ DEVSQ VAR.S NORM.S.DIST NORM.DIST T.DIST T.DIST.RT T.DIST.2T CHISQ.DIST CHISQ.DIST.RT F.DIST F.DIST.RT POISSON.DIST BINOM.DIST EXPON.DIST GAMMA.DIST WEIBULL.DIST BETA.DIST " +
            "GAMMA ERFC MDETERM SECH CSCH ATAN2 RADIANS IMEXP IMSQRT CONVERT DDB NPV PV FV PMT");
        var b = new Book();
        // Two cells of 1E-160 multiply to 1E-320.
        b.F("A1", "=1E-160").F("A2", "=1E-160").F("A3", "=2^-1022").F("B1", "=2^-512").Set("B2", 0).Set("C1", 0).F("C2", "=2^-512");
        foreach (string f in new[]
        {
            "=A1*A2", "=A1*A2*1E100", "=1E-300/1E300", "=1E-300*1E-300", "=1E-300%%%%%%", "=A3/2", "=A3/2*2", "=-(A3/2)", "=2^-1074", "=2^-1030*2^20", "=1E-200^2", "=1E-300^1.5", "=(-1E-200)^3", "=POWER(1E-200,2)", "=EXP(-800)",
            "=PRODUCT(A1:A2)", "=SUMSQ(A1:A2)", "=SUMPRODUCT(A1:A2,A1:A2)", "=SUMPRODUCT(A1:A2*A1:A2)", "=SUM(A1:A2*A1:A2)", "=MMULT(A1,A2)", "=SUMX2MY2(A1,2*A2)", "=DEVSQ(A1,3*A2)", "=VAR.S(A1,3*A2)", "=AVERAGE(A3,0)/A3",
            "=MDETERM(B1:C2)", "=MDETERM(B1:C2)*2^1000*2^24", "=NORM.S.DIST(-40,TRUE)", "=NORM.S.DIST(-40,FALSE)", "=NORM.DIST(1000,0,1,TRUE)*0+NORM.DIST(-1000,0,1,TRUE)", "=NORM.DIST(1000,0,1,FALSE)",
            "=T.DIST(-1E10,50,TRUE)", "=T.DIST.RT(1E10,50)", "=T.DIST.2T(1E10,50)", "=T.DIST(1E10,50,FALSE)", "=CHISQ.DIST.RT(5000,3)", "=CHISQ.DIST(1E-200,5,TRUE)", "=CHISQ.DIST(5000,3,FALSE)", "=F.DIST.RT(1E200,10,10)",
            "=F.DIST(1E-200,10,10,TRUE)", "=POISSON.DIST(0,1000,FALSE)", "=POISSON.DIST(0,1000,TRUE)", "=BINOM.DIST(0,1000,0.9,FALSE)", "=BINOM.DIST(0,1000,0.9,TRUE)", "=EXPON.DIST(1000,1,FALSE)", "=GAMMA.DIST(2000,2,1,FALSE)",
            "=GAMMA.DIST(1E-200,2,1,TRUE)", "=WEIBULL.DIST(100,2,1,FALSE)", "=WEIBULL.DIST(1E-200,2,1,TRUE)", "=BETA.DIST(1E-200,3,2,TRUE)", "=BETA.DIST(1E-200,3,2,FALSE)", "=NEGBINOM.DIST(0,1000,0.1,FALSE)", "=BINOM.DIST.RANGE(1000,0.1,1000)",
            "=LOGNORM.DIST(1E-300,0,1,TRUE)", "=PHI(50)", "=ERFC(30)", "=ERF(30,31)", "=GAMMA(-171.5)", "=SECH(800)", "=CSCH(800)", "=ATAN2(1E300,1E-300)", "=RADIANS(1E-307)", "=IMABS(\"1E-309\")", "=IMARGUMENT(\"1E300+1E-300i\")",
            "=IMEXP(\"-800\")", "=IMSQRT(\"1E300+1E-300i\")", "=IMPRODUCT(\"1E-200\",\"1E-200\")", "=IMPOWER(\"1E-200\",2)", "=IMDIV(\"1E-200\",\"1E200\")", "=IMCSCH(\"800\")", "=CONVERT(1E-300,\"ym\",\"Ym\")", "=1E-310+0", "=1.5E-315*1E100",
            "=DDB(1000,0,1000,900,900)", "=NPV(1E300,0,1)", "=PV(1,2000,0,100)", "=FV(-0.5,2000,0,100)", "=SERIESSUM(1E-200,2,1,{1})", "=FISHER(1E-320)", "=TANH(1E-309)", "=PERCENTOF(1E-300,1E300)", "=STANDARDIZE(1E-300,0,1E300)",
        })
        {
            var v = b.Eval(f);
            T.True(!b.Usable("Z100") && !(v.IsNumber && v.Number != 0), $"{f}: something less than any number is shown as 0 for viewing only, got {Book.Show(v)}{(b.Usable("Z100") ? ", for use" : "")}");
        }
        // The next numbers are held as they are: the least is 2.2250738585072014E-308.
        Is(b, "=A3", 2.2250738585072014e-308); Is(b, "=A1*1E-140", 1e-300, within: 1e-15); Is(b, "=2^-1000/2^22", Math.ScaleB(1, -1022)); Is(b, "=NORM.S.DIST(-37,TRUE)", 5.725571222524e-300, within: 1e-12);
    }

    static void Nothing()
    {
        T.Covers("POISSON.DIST BINOM.DIST CHISQ.DIST F.DIST GAMMA.DIST WEIBULL.DIST EXPON.DIST BETA.DIST GAUSS ERF T.INV NORM.S.INV STANDARDIZE DEVSQ SLN SYD DB DDB VDB");
        var b = new Book();
        b.Set("A1", 0).Set("A2", 5).Set("A3", 5);
        foreach (string f in new[]
        {
            "=A1*A2", "=0/7", "=0*1E300", "=0%", "=0^2", "=PRODUCT(A1:A2)", "=SUM(A2,-A3)", "=A2-A3", "=DEVSQ(A2:A3)", "=VAR.S(A2:A3)", "=SUMXMY2(A2,A3)", "=MMULT(A1,A2)", "=POISSON.DIST(3,0,FALSE)", "=BINOM.DIST(3,5,0,FALSE)",
            "=BINOM.DIST(3,5,1,TRUE)", "=CHISQ.DIST(0,3,TRUE)", "=CHISQ.DIST(0,3,FALSE)", "=F.DIST(0,3,4,TRUE)", "=GAMMA.DIST(0,2,1,TRUE)", "=WEIBULL.DIST(0,2,1,TRUE)", "=EXPON.DIST(0,1,TRUE)", "=BETA.DIST(0,2,3,TRUE)", "=GAUSS(0)",
            "=ERF(0)", "=ERFC(-1)-ERFC(-1)", "=T.INV(0.5,7)", "=NORM.S.INV(0.5)", "=STANDARDIZE(5,5,2)", "=T.INV.2T(1,7)", "=CHISQ.INV(0,3)", "=SLN(100,100,5)", "=SYD(100,100,5,1)", "=DDB(100,100,5,1)", "=VDB(100,100,5,0,1)", "=DB(0,100,5,1)",
            "=SIN(0)", "=TAN(0)", "=ASIN(0)", "=ATAN(0)", "=SINH(0)", "=LN(1)", "=LOG10(1)", "=DEGREES(0)", "=RADIANS(0)", "=ATAN2(5,0)", "=GAMMALN(1)", "=CONVERT(0,\"m\",\"ft\")", "=IMABS(0)", "=IMARGUMENT(5)", "=NPV(0.1,0,0)", "=PV(0.1,5,0)",
            "=FV(0.1,5,0)", "=PMT(0.1,5,0)", "=RRI(5,100,100)", "=PDURATION(0.1,100,100)", "=PERCENTOF(0,5)", "=MIRR({-1,1},0,0)",
        }) Is(b, f, 0);
        foreach (string f in new[] { "=IMSUB(\"1+i\",\"1+i\")", "=IMPRODUCT(0,\"1+i\")", "=IMSQRT(0)" }) T.True(b.Eval(f) is { IsText: true, Text: "0" } && b.Usable("Z100"), f + " is 0");
        T.True(b.Eval("=IMSQRT(-1)") is { IsText: true, Text: "i" } && b.Usable("Z100"), "the square root of -1 is i, with no real part");
    }

    static void Readers()
    {
        T.Covers("IF IFERROR SUMIF COUNTIF SEQUENCE");
        var b = new Book();
        b.F("A1", "=1E-160*1E-160").F("A2", "=A1=0").F("A3", "=IF(A1=0,999,1)").F("A4", "=IFERROR(1/A1,5)").F("A5", "=A1*1E300*1E20").F("A6", "=SUM(A1,1)").F("A7", "=COUNTIF(A1,0)").F("A8", "=SUMIF(A1,0,B1)").F("A9", "=A1&\"\"");
        b.Set("B1", 7).F("B2", "=SUM(1E-200*1E-200,1)").F("B3", "=IF(1E-200*1E-200>0,1,2)").F("C1", "=SEQUENCE(3)*1E-200*1E-200").F("D1", "=C2+1").F("E1", "=B1*2").F("E2", "=IFERROR(E1,A1)").F("E3", "=IF(TRUE,E1,A1)");
        b.W.AddSheet("Other");
        b.W.FindSheet("Other")!.SetFormula(0, 0, "=S1!A3+1");
        b.Calc();
        foreach (string cell in new[] { "A1", "A2", "A3", "A4", "A5", "A6", "A7", "A8", "A9", "B2", "B3", "C1", "C2", "D1" }) T.True(!b.Usable(cell), $"{cell} {b.S.GetFormula(Book.At(cell).Row, Book.At(cell).Col)}: for viewing only");
        T.True(!b.W.FindSheet("Other")!.IsUsable(0, 0), "a formula on another worksheet: for viewing only");
        foreach (string cell in new[] { "E1", "E2", "E3" }) T.True(b.Usable(cell), $"{cell} does not read it, and is for use");
        // A number of a file that is less than any with all its figures has lost some: 1E-320 is one of 2,024 steps of the least one.
        var d = new Book();
        d.Set("A1", 1e-320).Set("A2", 5).Set("A3", 2.2250738585072014e-308).Set("B1", 1).Set("B2", 2).Set("B3", 3);
        foreach (string f in new[]
        {
            "=A1", "=A1*1E300", "=A1=0", "=SUM(A1:A3)", "=SUM(A1:A3*1)", "=SUMPRODUCT(A1:A3,B1:B3)", "=COUNTIF(A1:A3,0)", "=SUMIF(A1:A3,\">1\",B1:B3)", "=SUMIF(B1:B3,\"<9\",A1:A3)", "=SUMIFS(A1:A3,B1:B3,1)", "=SUBTOTAL(9,A1:A3)",
            "=AGGREGATE(14,6,A1:A3,1)", "=MAX(A1:A3)", "=MEDIAN(A1:A3)", "=MATCH(0,A1:A3,0)", "=VLOOKUP(5,A1:B3,2,FALSE)", "=XLOOKUP(1,B1:B3,A1:A3)", "=IF(A1>0,1,2)", "=IFERROR(1/A1,7)", "=INDEX(A1:A3,1)", "=MMULT(A1,A2)", "=STDEV.S(A1:A3)", "=RANK(5,A1:A3)",
        })
        {
            d.Eval(f);
            T.True(!d.Usable("Z100"), $"{f}, A1 being 1E-320: for viewing only");
        }
        foreach (string f in new[] { "=SUM(A2:A3)", "=A2*2", "=SUM(B1:B3)", "=COUNTIF(B1:B3,1)", "=SUMIFS(A1:A3,B1:B3,2)", "=ROWS(A1:A3)", "=INDEX(A1:A3,2)" })
        {
            d.Eval(f);
            T.True(d.Usable("Z100"), $"{f}, A1 being 1E-320: does not read it, and is for use");
        }
        d.Set("A1", 7);
        d.Eval("=SUM(A1:A3)");
        T.True(d.Usable("Z100"), "with another number there the total is for use");
        // A file's 0 for it is no better.
        var c = new Book();
        c.Saved("A1", "=1E-160*1E-160", Value.Num(0)).Saved("A2", "=A1=0", Value.Bool(true)).Saved("A3", "=IF(A1=0,999,1)", Value.Num(999)).Saved("A4", "=2+3", Value.Num(5));
        c.W.VerifySaved();
        foreach (string cell in new[] { "A1", "A2", "A3" }) T.True(!c.Usable(cell), $"{cell} of a file: for viewing only");
        T.True(c.Usable("A4"), "and its neighbour is for use");
    }

    static void Steps()
    {
        T.Covers("PMT IPMT PPMT PV FV NPV XNPV SERIESSUM MIRR RRI PDURATION NPER STANDARDIZE PERCENTRANK.INC PERCENTRANK.EXC NORM.DIST COVARIANCE.S SUMPRODUCT MINVERSE MDETERM");
        var b = new Book();
        // The table of finding 8, and its kin: worked out in exact fractions.
        Is(b, "=PMT(1,1025,4)", -4); Is(b, "=IPMT(1,1024,1025,4)", -3); Is(b, "=PPMT(1,1024,1025,4)", -1); Is(b, "=IPMT(1,1025,1025,4)", -2); Is(b, "=PPMT(1,1025,1025,4)", -2);
        Is(b, "=FV(-0.5,1075,0,-(2^1023))*2^52", 1); Is(b, "=NPV(1,VSTACK(SEQUENCE(1023,1,0,0),2^1023))", 0.5); Is(b, "=XNPV(1,HSTACK(-0.25,2^1023),{40000,413760})", 0.25);
        Is(b, "=SERIESSUM(1E-200,2,1,{1E300})*1E100", 1, within: 1e-15); Is(b, "=SERIESSUM(0.1,322,1,{1E300})*1E22", 1, within: 4e-14); Is(b, "=MIRR(VSTACK(-1E200,SEQUENCE(399,1,0,0),1E-200),0,0)", -0.9, within: 1e-15);
        Is(b, "=PMT(0.1,100000,10000)", -1000, within: 1e-15); Is(b, "=PMT(0.05,10000,10000)", -500, within: 1e-15); Is(b, "=PV(0.05,10000,-100)", 2000, within: 1e-15); Is(b, "=PMT(0.06,1E100,10000,500,1)", -566.03773584905662, within: 1e-15);
        Is(b, "=CUMIPMT(0.05,20000,1000,1,20000,0)", -999000, within: 1e-15); Is(b, "=RRI(5,1E-300,1E300)", 1e120, within: 1e-13); Is(b, "=PDURATION(0.025,1E-300,1E300)", 55949.9749465612, within: 1e-13);
        Is(b, "=RRI(12,1000,1000.0000001)", 8.333333332951388e-12, within: 3e-6); Is(b, "=RRI(1E16,10000,11000)", 9.53101798043248605e-18, within: 1e-15); Is(b, "=PDURATION(1E-12,2000,2200)", 95310179804.372509, within: 1e-14);
        // Finding 9: with sizes beyond the numbers there are, what is left was not compared with anything.
        Is(b, "=NPV(0.01,9.7E307,-9.797E307)", 0);
        // The difference of two numbers may be too large where a share of it is not.
        Is(b, "=PERCENTRANK.INC({-1.7E308,1.7E308},0)", 0.5); Is(b, "=PERCENTRANK.EXC({-1.7E308,1.7E308},0)", 0.5); Is(b, "=STANDARDIZE(1.7E308,-1.7E308,1.7E308)", 2, within: 1e-15); Is(b, "=NORM.DIST(1.7E308,-1.7E308,1.7E308,TRUE)", 0.97724986805182079, within: 1e-14);
        Is(b, "=PERCENTILE.INC({-1.7E308,1.7E308},0.5)", 0); Is(b, "=AVERAGE(1.7E308,1.7E308)", 1.7e308); Is(b, "=MEDIAN(1.7E308,1.7E308)", 1.7e308); Is(b, "=TRIMMEAN({1.7E308,1.7E308,1.7E308},0)", 1.7e308);
        for (int i = 1; i <= 4; i++) b.F($"A{i}", $"={i}*1E-160").F($"B{i}", $"={i}*1E160");
        Is(b, "=COVARIANCE.S(A1:A4,B1:B4)", 5.0 / 3, within: 1e-15); Is(b, "=SUMPRODUCT(A1:A4,B1:B4)", 30, within: 1e-15); Is(b, "=SLOPE(A1:A4,{1;2;3;4})*1E160", 1, within: 1e-15); Is(b, "=SLOPE(A1:A4,B1:B4)", 0, usable: false); Is(b, "=CORREL(A1:A4,A1:A4)", 1);
        b.F("D1", "=2^1022").F("E1", "=D1").F("D2", "=D1").F("E2", "=-D1").F("G1", "=2^-512").Set("G2", 0).Set("H1", 0).F("H2", "=G1");
        b.Calc();
        // Its inverse holds 2^-1023, which is less than any number: the product with it is no unit matrix, and says so.
        foreach (string f in new[] { "=INDEX(MINVERSE(D1:E2),1,1)", "=INDEX(MMULT(D1:E2,MINVERSE(D1:E2)),1,1)", "=MDETERM(G1:H2)", "=MDETERM(G1:H2)/G1/G1" })
        {
            b.Eval(f);
            T.True(!b.Usable("Z100"), f + ": for viewing only");
        }
        Is(b, "=INDEX(MINVERSE(D1:E2/2),1,1)*2^1000", Math.ScaleB(1, -22)); Is(b, "=INDEX(MINVERSE(G1:H2),1,1)", Math.ScaleB(1, 512));
    }

    static void WithoutInterest()
    {
        T.Covers("PMT PPMT FV PV NPER IPMT");
        var b = new Book();
        // Three of a tenth and -0.3 are nothing as decimals. A sum of sixteen figures is no decimal that anyone typed: its last figure decides nothing.
        Is(b, "=FV(0,3,0.1,-0.3)", 0); Is(b, "=PV(0,3,0.1,-0.3)", 0); Is(b, "=PMT(0,3,0.3,-0.3)", 0); Is(b, "=NPER(0,0.1,0.3,-0.3)", 0); Is(b, "=PPMT(0,1,3,0.3,-0.3)", 0);
        Is(b, "=PMT(0,1,1000000000000.01,-1000000000000)*100", -1); Is(b, "=PPMT(0,1,1,1000000000000.01,-1000000000000)*100", -1); Is(b, "=FV(0,1,0,1000000000000.01)*100", -100000000000001);
        Is(b, "=FV(0,1,1000000000000.01,-1000000000000)*100", -1); Is(b, "=NPER(0,1,1000000000000.01,-1000000000000)*100", -1); Is(b, "=PMT(0,12,1200)", -100); Is(b, "=IPMT(0,1,12,1200)", 0);
        b.F("A1", "=1/3").F("A2", "=-A1*3");
        foreach (string f in new[] { "=FV(0,3,A1,A2+2^-54)", "=PMT(0,7,A1,-A1+2^-54)" })
        {
            var v = b.Eval(f);
            T.True(v.IsNumber && (v.Number != 0 || !b.Usable("Z100")), $"{f}: thirds that leave something are never nothing for use, got {Book.Show(v)}");
        }
    }

    /// <summary>
    /// EXPON.DIST(7.45E-298,1E300,FALSE) is e^-745 times 1E300. The least number there is stood for the first, and the density was 4.94E-24
    /// instead of 2.82E-24, for use (Codex, 30 December 2026). All densities against exact decimals: compare-density.py.
    /// </summary>
    static void Densities()
    {
        T.Covers("EXPON.DIST EXPONDIST WEIBULL.DIST WEIBULL NORM.DIST NORMDIST GAMMA.DIST GAMMADIST LOGNORM.DIST BETA.DIST CHISQ.DIST F.DIST T.DIST");
        var b = new Book();
        foreach (string f in new[] { "EXPON.DIST(7.45E-298,1E300,FALSE)", "EXPONDIST(7.45E-298,1E300,FALSE)", "WEIBULL.DIST(7.45E-298,1,1E-300,FALSE)", "WEIBULL(7.45E-298,1,1E-300,FALSE)", "GAMMA.DIST(7.45E-298,1,1E-300,FALSE)", "GAMMADIST(7.45E-298,1,1E-300,FALSE)" })
        {
            Is(b, $"={f}*1E24", 2.8223507304717746, within: 2e-13);
            Is(b, $"=IF({f}*1E24>4,77,33)", 33);
        }
        foreach (string f in new[] { "NORM.DIST(3.856E-299,0,1E-300,FALSE)", "NORMDIST(3.856E-299,0,1E-300,FALSE)", "NORM.DIST(-3.856E-299,0,1E-300,FALSE)" }) Is(b, $"={f}*1E24", 5.3753925121631124, within: 2e-13);
        Is(b, "=GAMMA.DIST(7.45E-298,3,1E-300,FALSE)*1E24", 783237.60709009353, within: 2e-13); Is(b, "=LOGNORM.DIST(1E-300,-653,1,FALSE)", 5.4182419186654826e-11, within: 1e-11);
        Is(b, "=WEIBULL.DIST(1E-33,110,1E-30,FALSE)", 1.0999999999999966e-295, within: 1e-12); Is(b, "=BETA.DIST(1E-307,50,2,FALSE,0,1E-300)", 2.5499997449999855e-40, within: 1e-12);
        // Twice the scale is half the density, to the last figure, wherever the two lie.
        var dice = new Random(30);
        int compared = 0;
        double Two(double low, double high) => low + dice.NextDouble() * (high - low);
        for (int i = 0; i < 400; i++)
        {
            double far = Two(600, 1300), scale = Two(1, 2);
            var (name, x, before, after, by) = (i % 6) switch
            {
                0 => ("EXPON.DIST", far, "", "", -1),
                1 => ("NORM.DIST", Math.Sqrt(2 * far), "0,", "", 1),
                2 => ("GAMMA.DIST", far, $"{dice.Next(1, 9) / 2.0},", "", 1),
                3 => ("WEIBULL.DIST", Math.Sqrt(far), "2,", "", 1),
                4 => ("BETA.DIST", Two(0.0001, 0.02), $"{dice.Next(150, 300)},3,", "0,", 1),
                _ => ("NORMDIST", -Math.Sqrt(2 * far), "0,", "", 1),
            };
            double Density(int power)
            {
                b.Set("A1", Math.ScaleB(x * scale, power)).Set("B1", Math.ScaleB(by < 0 ? 1 / scale : scale, by * power));
                var v = b.Eval(after == "" ? $"={name}(A1,{before}B1,FALSE)" : $"={name}(A1,{before}FALSE,{after}B1)");
                return v.IsNumber && b.Usable("Z100") ? v.Number : double.NaN;
            }
            int least = (int)Two(-1000, -900), other = (int)Two(-900, -700);
            double one = Density(least), two = Density(other);
            if (double.IsNaN(one) || double.IsNaN(two)) continue;
            compared++;
            T.True(Math.Abs(Math.ScaleB(one, least - other) - two) <= 4e-16 * two, $"{name} at {x:R} scales of {scale:R}: {one:R} at 2^{least} and {two:R} at 2^{other}");
        }
        T.True(compared > 150, $"{compared} densities compared");
        T.Note($"{compared} densities at two scales.");
    }

    /// <summary>x / scale and its like may be less than a double holds in full, and an answer made of them of any size: the root of a chance, a quantile times its scale.</summary>
    static void Shares()
    {
        T.Covers("GAMMA.DIST GAMMA.INV GAMMAINV BETA.DIST BETADIST BETA.INV BETAINV F.DIST F.DIST.RT FDIST F.INV F.INV.RT FINV");
        var b = new Book();
        foreach (string f in new[]
        {
            "GAMMA.DIST(1.234E-200,0.5,1E120,TRUE)", "GAMMA.DIST(1.234E-200,0.5,1E120,FALSE)", "GAMMA.INV(1E-155,0.5,1E300)", "GAMMAINV(1E-155,0.5,1E300)", "BETA.DIST(1.234E-300,0.5,0.5,TRUE,0,1E20)", "BETADIST(1.234E-300,0.5,0.5,0,1E20)",
            "BETA.INV(1E-155,0.5,0.5,0,1E300)", "BETAINV(1E-155,0.5,0.5,0,1E300)", "BETA.INV(1E-200,0.5,0.5,0,1E300)", "F.DIST(1E-307,1,1E10,TRUE)", "F.DIST(1E-307,1,1E10,FALSE)", "F.DIST.RT(1E305,1E10,1)", "FDIST(1E305,1E10,1)", "F.INV(1E-150,1,1E10)",
            "F.INV.RT(1E-150,1E10,1)", "FINV(1E-150,1E10,1)", "F.DIST(1E305,1E10,1,FALSE)", "BETA.DIST(0,2,2,FALSE,-1E308,1E308)",
        })
            foreach (string whole in new[] { "=" + f, $"=IFERROR({f},5)", $"=IF({f}>1,2,3)" })
            {
                b.Eval(whole);
                T.True(!b.Usable("Z100"), $"{whole}: for viewing only, found {Book.Show(b.V("Z100"))}");
            }
        Is(b, "=GAMMA.DIST(1.234E-180,0.5,1E100,TRUE)", 1.2534662333717613e-140, within: 1e-13); Is(b, "=GAMMA.DIST(1.234E-180,0.5,1E100,FALSE)", 5.0788745274382547e39, within: 1e-13);
        Is(b, "=F.DIST(1E-290,1,1E10,TRUE)", 7.978845607829183e-146, within: 1e-12); Is(b, "=GAMMA.INV(0.5,1,1E300)", 6.9314718055994531e299, within: 1e-14); Is(b, "=BETA.INV(0.25,1,1,0,1E300)", 2.5e299, within: 1e-14);
        // A file that agrees was made from the same few figures.
        var v = b.Eval("=GAMMA.DIST(1.234E-200,0.5,1E120,TRUE)");
        var c = new Book();
        c.Saved("A1", "=GAMMA.DIST(1.234E-200,0.5,1E120,TRUE)", v).Saved("A2", "=A1*2", Value.Num(2 * v.Number));
        c.W.VerifySaved();
        T.True(!c.Usable("A1") && !c.Usable("A2"), "a saved answer that agrees does not make it fit for use");
    }

    /// <summary>
    /// The number before a power of two is half as far from it as the one after it, and the shortest text that .NET writes for the power may read
    /// as the one before it. A row of UNIQUE is recognised by its texts.
    /// </summary>
    static void Powers()
    {
        for (int power = -1022; power <= 1023; power++)
            foreach (double x in (double[])[Math.ScaleB(1, power), Math.BitDecrement(Math.ScaleB(1, power)), Math.BitIncrement(Math.ScaleB(1, power))])
                T.True(double.Parse(Value.RoundTrip(x), System.Globalization.CultureInfo.InvariantCulture) == x, $"2^{power}: {Value.RoundTrip(x)}");
        foreach (int power in (int[])[-25, -958])
        {
            var b = new Book().Set("B1", "x").Set("B2", "x").Set("B3", "x");
            b.S.SetNumber(0, 0, Math.ScaleB(1, power)); b.S.SetNumber(1, 0, Math.BitDecrement(Math.ScaleB(1, power))); b.S.SetNumber(2, 0, Math.ScaleB(1, power));
            Is(b, "=ROWS(UNIQUE(A1:B3))", 2);
            Is(b, "=ROWS(UNIQUE(A1:A3))", 2);
        }
    }

    /// <summary>
    /// The inverse of finding 6: its element in the first row and the fourth column is 1 but for a little, and 0 modulo 2^61 - 1. Others like it are
    /// 0 modulo other primes, or hold a true 0 in the same place.
    /// </summary>
    /// <summary>Steps that lost figures without a word: a review of the code found them on 30 December 2026.</summary>
    static void Unnoticed()
    {
        T.Covers("WEIBULL.DIST WEIBULL HYPGEOM.DIST HYPGEOMDIST SEQUENCE MINVERSE MDETERM");
        var b = new Book();
        // 1E18 less 100 is not told from 1E18, nor what can happen from what cannot.
        foreach (string f in new[] { "HYPGEOM.DIST(100,1E18,100,1E18,TRUE)", "HYPGEOM.DIST(100,1E18,100,1E18,FALSE)", "HYPGEOMDIST(100,1E18,100,1E18)", "HYPGEOM.DIST(0,5,1E17,2E17,FALSE)" })
            T.True(b.Eval("=" + f).Error == ErrorCode.Unsupported, f);

        // The share x / scale rounded, raised to a large power: decimals of 60 figures give what is wanted. (99.9 and 1.0000001 are not
        // exactly themselves as doubles, which shows with such powers.)
        b.Set("A1", 9000000000000001); b.Set("A2", 9000000000000000);
        foreach (string f in new[] { "WEIBULL.DIST", "WEIBULL" })
        {
            Is(b, $"={f}(A1,A2,A2,TRUE)", 0.93401196415468746, usable: false, within: 1e-15);
            Is(b, $"={f}(A1,A2,A2,FALSE)", 0.17937407873401717, usable: false, within: 1e-15);
            Is(b, $"={f}(100.5,250,100,TRUE)", 0.96917683526125642, within: 1e-15); Is(b, $"={f}(100.5,250,100,FALSE)", 0.26678819790449466, within: 1e-15);
            Is(b, $"={f}(99.9,5000,100,TRUE)", 0.0066985758044842796, within: 1e-12); Is(b, $"={f}(99.9,5000,100,FALSE)", 0.33413864273833993, within: 5e-12);
            Is(b, $"={f}(1.0000001,1000000,1,TRUE)", 0.66884572101718087, within: 1e-10); Is(b, $"={f}(0.7,130,1,TRUE)", 7.2902966712682969e-21, within: 2e-14);
        }

        // An element too small for a double, down and across, beside text in its column and not.
        foreach (bool text in new[] { false, true })
            foreach (bool down in new[] { false, true })
            {
                var c = new Book();
                if (text) c.Set("A50", "x").Set("B50", "y");
                c.F("A1", down ? "=SEQUENCE(2,1,1.1E-307,-1E-307)" : "=SEQUENCE(1,2,1.1E-307,-1E-307)");
                string small = down ? "A2" : "B1", both = down ? "A1:A2" : "A1:B1";
                c.F("D1", $"={small}*1E300").F("D2", $"=IF({small}>0,999,1)").F("D3", $"=SUM({both})*1E300").F("D4", $"=COUNTIF({both},\">0\")").F("D5", $"=MIN({both})=0").Calc();
                T.True(c.V(small).IsNumber && c.V(small).Number == 0, $"{small} shows {Book.Show(c.V(small))}");
                foreach (string at in new[] { "A1", small, "D1", "D2", "D3", "D4", "D5" }) T.True(!c.Usable(at), $"{at} {(down ? "down" : "across")}{(text ? " beside text" : "")}: {Book.Show(c.V(at))}");
            }

        // A pivot that became 0 as the rows and columns were made alike in size is no 0 of the matrix.
        void Matrix(double p, double q, double r, Action<Book> look)
        {
            var c = new Book();
            c.Set("A1", p); c.Set("B1", q); c.Set("A2", 0); c.Set("B2", r);
            look(c);
        }
        Matrix(Math.ScaleB(1, 600), Math.ScaleB(1, -600), Math.ScaleB(1, -900), c =>
        {
            T.True(c.Eval("=INDEX(MINVERSE(A1:B2),1,2)").Error == ErrorCode.Unsupported || c.V("Z100").Number == -Math.ScaleB(1, -300) || !c.Usable("Z100"), $"minus 2^-300: {Book.Show(c.V("Z100"))}");
            Is(c, "=MDETERM(A1:B2)", Math.ScaleB(1, -300));
        });
        Matrix(1e200, 1, 1e200, c =>
        {
            foreach (string f in new[] { "INDEX(MINVERSE(A1:B2),1,2)", "INDEX(MINVERSE(A1:B2),1,2)*1E300", "INDEX(MINVERSE(A1:B2),2,1)" }) Is(c, "=" + f, 0, usable: false);
        });
        Matrix(1e100, 1, 1e100, c => { Is(c, "=INDEX(MINVERSE(A1:B2),1,2)", -1e-200, within: 1e-15); Is(c, "=INDEX(MINVERSE(A1:B2),2,1)", 0); });
    }

    /// <summary>
    /// The payments of one day are one payment, exactly added; and where two rates meet, or large payments hide the small
    /// ones that decide the rate, no figure of it is for use beyond the ones that are certain.
    /// </summary>
    static void Settled()
    {
        T.Covers("XIRR IRR RATE");
        var b = new Book();
        b.Set("A1", -100); b.Set("A2", 1e20); b.Set("A3", -1e20); b.Set("A4", -100); b.Set("A5", 240);
        for (int i = 1; i <= 5; i++) b.Set("B" + i, i < 5 ? 40000 : 40365);
        foreach (string guess in new[] { "", ",0.15", ",3" }) Is(b, $"=XIRR(A1:A5,B1:B5{guess})", 0.2, within: 1e-8);
        // Of different days they are not added; and what is left of the large ones is not known then.
        b.Set("B2", 40001); b.Set("B3", 40001); Is(b, "=XIRR(A1:A5,B1:B5)", 0.2, within: 1e-8);
        b.Set("B2", 40001); b.Set("B3", 40002); b.Eval("=XIRR(A1:A5,B1:B5)"); T.True(!b.Usable("Z100"), "large payments a day apart: " + Book.Show(b.V("Z100")));

        // -100, 220 and -121 have one rate, twice: 10 %.
        var c = new Book();
        c.Set("A1", -100); c.Set("A2", 220); c.Set("A3", -121); c.Set("B1", 40000); c.Set("B2", 40365); c.Set("B3", 40730);
        foreach (string f in new[] { "IRR(A1:A3)", "IRR(A1:A3,0.09)", "XIRR(A1:A3,B1:B3)", "XIRR(A1:A3,B1:B3,0.11)", "RATE(2,-220,100,341)", "RATE(2,-220,100,341,0,0.12)" })
        {
            c.Eval("=" + f);
            T.True(!c.Usable("Z100") && c.V("Z100") is var v && (v.IsError || Math.Abs(v.Number - 0.1) < 1e-5), f + " " + Book.Show(c.V("Z100")));
        }
        // A little apart, they are two rates again, and each is for use: 9 % and 11 %.
        c.Set("A3", -120.99);
        Is(c, "=IRR(A1:A3,0.08)", 0.09, within: 1e-8); Is(c, "=IRR(A1:A3,0.12)", 0.11, within: 1e-8);
        Is(c, "=RATE(2,-220,100,340.99,0,0.08)", 0.09, within: 1e-8);
        Is(c, "=XIRR(A1:A3,B1:B3,0.08)", 0.09, within: 1e-7);
        // And plain ones.
        c.Set("A3", 5); c.Set("A2", 100);
        Is(c, "=IRR(A1:A3)", (100 + Math.Sqrt(100 * 100 + 4 * 100 * 5)) / 200 - 1, within: 1e-10);
        Is(c, "=RATE(48,-200,8000)", 0.0077014724882014, within: 1e-8);
        c.Set("A1", -1e9); c.Set("A2", 1.15e9); c.Set("A3", 1); Is(c, "=IRR(A1:A3)", 0.15 + 1e-9 / 1.15, within: 1e-10);
    }

    static void Zeros()
    {
        T.Covers("MINVERSE");
        int right = 0, refused = 0;
        foreach (int a in (int[])[550, 200, 40, 3])
            foreach (int prime in (int[])[2, 3, 5, 7, 13, 17, 19, 31, 61, 89, 107, 127])
                foreach (bool zero in (bool[])[false, true])
                {
                    double t = Math.ScaleB(1, -a), d = zero ? -t : -Math.ScaleB(1, -a - prime);
                    double[,] m = { { t, t, t, 0, 1 }, { 0, 1, 0, t, 0 }, { 0, 0, 1, d, 0 }, { 0, 0, 0, t, 0 }, { 0, 0, 0, 0, 1 } };
                    var b = new Book();
                    for (int i = 0; i < 5; i++) for (int j = 0; j < 5; j++) b.S.SetNumber(i, j, m[i, j]);
                    var v = b.Eval("=INDEX(MINVERSE(A1:E5),1,4)");
                    // Minus the sum of t over t and d over t, over t: (t + d)/t^2 with the other rows taken out, which is the sum of the two shares of t.
                    double exact = zero ? 0 : (t + d) / t;
                    if (!b.Usable("Z100")) { refused++; b.Eval("=IFERROR(INDEX(MINVERSE(A1:E5),1,4),999)"); T.True(!b.Usable("Z100"), "a refusal is none of IFERROR's errors"); continue; }
                    T.True(v.IsNumber && Math.Abs(v.Number - exact) <= 1e-16 * Math.Abs(exact), $"t = 2^-{a}, {(zero ? "a true 0" : $"0 modulo 2^{prime} - 1")}: {Book.Show(v)}, exactly {exact:R}");
                    right++;
                }
        T.Note($"{right} elements are right, {refused} are refused.");
        T.True(right >= 60, "most are told");
        // The zeros of a triangle and of blocks are seen without any arithmetic, however far apart the sizes are.
        var c = new Book();
        for (int i = 0; i < 30; i++) for (int j = 0; j < 30; j++) c.S.SetNumber(i, j, j < i ? 0 : Math.ScaleB(i == j ? 8 : 1 + (i * 7 + j * 3) % 2, i * 37 % 200 - j * 53 % 200));
        // They are for use; what is counted by them is not, because a zero of an inverse is next to nothing in Excel at times.
        Is(c, "=SUMPRODUCT((MINVERSE(A1:AD30)=0)*1)", 435, usable: false);
        Is(c, "=INDEX(MINVERSE(A1:AD30),30,1)", 0); Is(c, "=INDEX(MINVERSE(A1:AD30),17,16)", 0);
    }
}
