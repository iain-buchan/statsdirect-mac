using System.Globalization;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// Excel's answers for odd numbers in each number argument of each function, one at a time (excel-numbers.txt): negative
/// parts, almost whole numbers, the ends of 16 and 32 bits, very large ones; and for everyday formulas with made-up numbers
/// (excel-everyday.txt). What this engine gives for use in an analysis must be Excel's answer, or stand in Differ with the
/// reason why it is not; the others are counted, and the count may not grow.
/// </summary>
static class NumberTests
{
    /// <summary>The most answers that may be otherwise than Excel's among those that are not for use: as many as there are now.</summary>
    static readonly Dictionary<EdgeTests.Judged, int> Most = new()
    {
        [EdgeTests.Judged.OtherError] = 5, [EdgeTests.Judged.NotCalculated] = 89,
        // PMT, IPMT and PPMT at a rate of -0.9999999: 1 + the rate has lost nine of its figures, here as in Excel.
        [EdgeTests.Judged.Other] = 3,
        // Quantiles and densities of next to nothing, less than any number, where a power runs over in Excel.
        [EdgeTests.Judged.Viewing] = 22,
    };

    static readonly Dictionary<EdgeTests.Judged, int> MostEveryday = new()
    {
        [EdgeTests.Judged.OtherError] = 0, [EdgeTests.Judged.NotCalculated] = 13,
        // BINOM.INV with a limit on a step, once an error in Excel and a hundred times the next count: see excel-binomial-steps.txt.
        [EdgeTests.Judged.Viewing] = 1,
        // And the 134,217,728th power of a complex number near 1: neither Excel nor this engine has it right beyond the seventh figure.
        [EdgeTests.Judged.Other] = 101,
    };

    /// <summary>One formula for each of the numbers.</summary>
    static IEnumerable<string> At(string template, string numbers) => numbers.Split(' ').Select(x => template.Replace("~", x, StringComparison.Ordinal));

    /// <summary>Answers that are not Excel's, by their reason.</summary>
    static readonly Dictionary<string, string> Differ = EdgeTests.Listed(
        ("the figure itself: Excel loses figures near 0 and 1, and has none for very large numbers",
        [
            .. At("ASINH(~)", "-0.0000001 0.0000001 1E300 -1E300"),
            .. At("ACOSH(~)", "1.0000001 1E300"),
            .. At("CONFIDENCE(~,2.5,50)", "0.0000001 0.999999 0.9999999"),
            .. At("CONFIDENCE.NORM(~,2.5,50)", "0.0000001 0.999999 0.9999999"),
            .. At("FISHER(~)", "-0.0000001 0.0000001"),
            .. At("FISHERINV(~)", "-0.0000001 0.0000001"),
            .. At("GAUSS(~)", "-0.0000001 0.0000001"),
            .. At("IMSQRT(~)", "1E300 -1E300"),
        ]),
        ("the quantile itself, as R has it: Excel's is a little off for very many degrees of freedom",
        [
            .. At("CONFIDENCE.T(0.05,2.5,~)", "65536 1000000 2147483646 2147483647 2147483647.5 2147483648 4294967296 1E10"),
            .. At("T.INV(0.3,~)", "32766 32767 32767.5 32768 65535 65536 1000000"),
            .. At("T.INV.2T(0.3,~)", "32766 32767 32767.5 32768 65535 65536 1000000"),
            .. At("TINV(0.3,~)", "32766 32767 32767.5 32768 65535 65536 1000000"),
            .. At("F.INV(0.3,~,10)", "1000000"),
            .. At("F.INV(0.3,4,~)", "32766 32767 32767.5 32768 65535 65536 1000000"),
            .. At("F.INV.RT(0.3,4,~)", "1000000"),
            .. At("FINV(0.3,4,~)", "1000000"),
            .. At("BETA.INV(0.3,2,~,0,1)", "32766 32767 32767.5 32768 65535 65536 1000000"),
            .. At("BETAINV(0.3,2,~,0,1)", "32766 32767 32767.5 32768 65535 65536 1000000"),
        ]),
        ("there is no such quantile, and Excel shows a number",
        [
            .. At("T.INV.2T(~,10)", "1.0000001 1.5 1.9999999"),
            .. At("TINV(~,10)", "1.0000001 1.5 1.9999999"),
        ]),
        ("a density or a present value next to nothing, where a power runs over in Excel",
        [
            .. At("WEIBULL(1.5,~,3,0)", "1000.5"),
            .. At("NPV(~,-10000,3000,4200)", "1E300 -1E300"),
            .. At("XNPV(~,{-100,60,70},{45000,45100,45400})", "1E300"),
        ]),
        ("a slope of nothing, where Excel shows what its rounding leaves",
        [
            .. At("TREND(L1:L5,I1:I5,~,1)", "1000000 2147483646 2147483647 2147483647.5 2147483648 -2147483648 -2147483649 4294967296 1E10 1E15 9007199254740992 1E16 1E100 1E300 -1E10 -1E300"),
        ]),
        ("the amount itself, by exact arithmetic: Excel loses figures to a rate close to nothing, and over very many periods",
        [
            .. At("FV(~,10,-200,-500,1)", "-0.0000001 0.0000001"),
            .. At("PV(~,20,500,0,0)", "-0.0000001 0.0000001"),
            .. At("PV(0.08,~,500,0,0)", "-0.0000001 0.0000001"),
            .. At("NPER(~,-100,-1000,10000,1)", "-0.0000001 0.0000001"),
            .. At("NPER(0.01,-100,-1000,~,1)", "1000.5"),
            .. At("IPMT(0.1,2,~,8000,0,1)", "1.0000001"),
            .. At("EFFECT(~,4)", "0.0000001"),
            .. At("YIELDMAT(43100,43500,43000,0,~,0)", "100.0123"),
            .. At("EFFECT(0.0525,~)", "32766 32767 32767.5 32768 65535 65536 1000000 2147483646 2147483647 2147483647.5 2147483648 4294967296 1E10 1E15 9007199254740992 1E16 1E100 1E300"),
            .. At("NOMINAL(~,4)", "0.0000001"),
            .. At("NOMINAL(0.053543,~)", "1000.5 32766 32767 32767.5 32768 65535 65536 1000000 2147483646 2147483647 2147483647.5 2147483648 4294967296 1E10 1E15 9007199254740992 1E16 1E100 1E300"),
            .. At("CUMIPMT(~,360,125000,13,24,0)", "0.0000001"),
            .. At("RRI(~,10000,11000)", "32767 32767.5 32768 65535 65536 1000000 2147483646 2147483647 2147483647.5 2147483648 4294967296 1E10 1E15 9007199254740992 1E16 1E100 1E300"),
            .. At("PDURATION(~,2000,2200)", "0.0000001"),
        ]),
        ("the power itself: Excel goes by an angle, and shows what its rounding leaves of the imaginary part",
        [
            .. At("IMPOWER(~,3)", "-2.5 -1.5 -1 -0.9999999 -0.5 -0.0000001 -32768 -32768.5 -32769"),
        ]),
        ("no number, as SIN of so large a number has none: Excel shows 0",
        [
            .. At("IMCOT(~)", "2147483646 2147483647 2147483647.5 2147483648 -2147483648 -2147483649 4294967296 1E10 1E15 9007199254740992 1E16 1E100 1E300 -1E10 -1E300"),
        ]),
        ("a type that there is not: Excel's answer changes from one time to the next",
        [
            .. At("WEEKNUM(45000,~)", "255 256 1000.5 32766 32767 32767.5 32768 -32768 -32768.5 -32769 65535 65536 1000000 2147483646 2147483647 2147483647.5 2147483648 -2147483648 -2147483649 4294967296 " +
                "1E10 1E15 9007199254740992 1E16 1E100 1E300 -1E10 -1E300 59 60 61 2958465 2958465.5 2958465.999999 2958466"),
        ]),
        ("there is no such rate, and Excel shows 2E+306",
        [
            .. At("RATE(~,-200,8000,0,0,0.1)", "-0.0000001"),
        ]),
        ("there is such a yield: Excel gives its search up",
        [
            .. At("YIELD(43100,44900,~,95.04287,100,2,0)", "255 256 1000.5 32766 32767 32767.5 32768 65535 65536 1000000 59 60 61 2958465 2958465.5 2958465.999999 2958466"),
            .. At("YIELD(43100,44900,0.0575,~,100,2,0)", "32766 32767 32767.5 32768 65535 65536 1000000 2958465 2958465.5 2958465.999999 2958466"),
            .. At("ODDFYIELD(39763,44256,39736,39873,~,84.5,100,2,0)", "255 256 1000.5 32766 32767 32767.5 32768 65535 65536 1000000 59 60 61 2958465 2958465.5 2958465.999999 2958466"),
            .. At("ODDFYIELD(39763,44256,39736,39873,0.0575,~,100,2,0)", "32766 32767 32767.5 32768 65535 65536 1000000 2958465 2958465.5 2958465.999999 2958466"),
        ]));

    static readonly Dictionary<string, string> DifferEveryday = EdgeTests.Listed(
        ("the figure itself: Excel takes two numbers next to each other from each other",
        [
            "ERF(3.942,4.58)", "ERF(3.933,5.89)", "ERF(3.93,5.01)", "ERF(3,4.07)", "ERF(3.68,3.14)", "ERF(3.82,4.37)", "ERF(3.04,5.07)", "ERF(3.21,4.72)",
            "FV(0.00025,175,-2870.14,342166.82,1)",
            "INDEX(LINEST({-2.8,65.7,23.7,9.7},{38.8,38.8,3.7,38.8},TRUE,TRUE),3,1)",
            "INDEX(LINEST({16,22,-18,31,86,-18,72,83,7},{42,30,8,4,10,41,28,47,35},TRUE,TRUE),3,1)",
            "INDEX(LINEST({56.3,9.48,-4.57,-4.31,17.03},{14.88,7.24,2.63,32.43,43.63},TRUE,TRUE),3,1)",
        ]),
        ("the interest, the periods and the rate themselves: Excel loses figures in 1 + a small rate",
        [
            "CUMIPMT(1E-12,10,1000,1,5,0)", "CUMIPMT(1E-9,10,1000,1,5,1)", "PDURATION(0.1268,253208.04,253471.33)", "PDURATION(1E-12,100,200)", "NPER(1E-12,-100,1000)", "EFFECT(0.1,1E10)", "NOMINAL(0.1,1E10)",
        ]),
        ("the power itself: Excel multiplies step by step, and what it rounds off adds up",
        [
            "(-1.0000001)^(1E6)", "(-1.0000001)^(1E9)", "(-1.0000001)^(-1E9)", "(-1.0000001)^(2147483649)", "(-0.999999999)^4294967294",
            "IMPOWER(\"-1\",42722829)", "IMPOWER(\"1+i\",1000)", "IMPOWER(\"1+i\",2000)",
        ]),
        ("the density at an end is without limit: Excel shows 0",
        [
            "BETA.DIST(0*4+2,0.5,0.5,FALSE,2,6)", "BETA.DIST(1*4+2,0.5,0.5,FALSE,2,6)", "BETA.DIST(0*4+2,0.5,1,FALSE,2,6)",
            "BETA.DIST(0*4+2,0.5,3,FALSE,2,6)", "BETA.DIST(1*4+2,1,0.5,FALSE,2,6)", "BETA.DIST(1*4+2,2,0.5,FALSE,2,6)",
        ]));

    public static void All()
    {
        T.Run("Excel's answers for odd numbers in every place", () => Compare("excel-numbers.txt", Most, Differ));
        T.Run("Excel's answers for everyday formulas", () => Compare("excel-everyday.txt", MostEveryday, DifferEveryday));
    }

    static void Compare(string file, Dictionary<EdgeTests.Judged, int> most, Dictionary<string, string> differ)
    {
        const int Column = 699, FirstRow = 1000;
        var book = new Workbook();
        var sheet = book.AddSheet("S1");
        sheet.SetHiddenRows([], false);
        var sets = new Dictionary<string, string[]>();
        var cases = new List<(string Formula, string Answer)>();
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, file)))
        {
            if (line[0] == '#') continue;
            string[] parts = line.Split('\t');
            if (parts[0] == "values") sets.Add(parts[1], parts[2].Split(' '));
            else if (parts[0] == "-") cases.Add((parts[1], parts[2]));
            else if (sets.TryGetValue(parts[0], out string[]? values))
            {
                int at = 0;
                foreach (string part in parts[2..])
                {
                    int x = part[0] == '"' ? -1 : part.IndexOf(" x ", StringComparison.Ordinal);
                    int times = x < 0 ? 1 : int.Parse(part[..x], CultureInfo.InvariantCulture);
                    for (int i = 0; i < times; i++) cases.Add((parts[1].Replace("~", values[at++], StringComparison.Ordinal), x < 0 ? part : part[(x + 3)..]));
                }
                T.True(at == values.Length, $"{parts[1]}: {at} answers for {values.Length} numbers");
            }
            else
            {
                var (row, col) = Book.At(parts[0]);
                if (parts[1][0] == '=') sheet.SetFormula(row, col, parts[1]);
                else sheet.SetValue(row, col, EdgeTests.Read(parts[1]));
            }
        }
        for (int i = 0; i < cases.Count; i++) sheet.SetFormula(FirstRow + i, Column, "=" + cases[i].Formula, FormulaKind.Ordinary);
        book.Recalculate();

        int asked = 0, usable = 0;
        var counts = new int[7];
        List<string> unexpected = [], lines = [];
        var listed = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < cases.Count; i++)
        {
            var (formula, there) = cases[i];
            if (there == "?") continue;
            // The sign of a currency is the region's: Excel ran in one that writes £, and this engine writes $.
            if (formula.StartsWith("DOLLAR(", StringComparison.Ordinal)) there = there.Replace('£', '$');
            asked++;
            Value here = sheet.GetValue(FirstRow + i, Column);
            bool forUse = sheet.GetState(FirstRow + i, Column).Usable;
            if (forUse) usable++;
            var judged = EdgeTests.Judge(here, there, EdgeTests.Allowed(formula));
            // Formerly approved as a more accurate yield. The computed number is
            // still required, but no reader may use it where Excel took an error.
            if (formula.StartsWith("YIELD(", StringComparison.Ordinal) && differ.ContainsKey(formula))
            {
                T.True(here.IsNumber && !forUse && judged == EdgeTests.Judged.Viewing, $"Expected a held yield, Excel {there}, here {Book.Show(here)}");
                listed.Add(formula);
                continue;
            }
            if (!forUse || judged is EdgeTests.Judged.Same or EdgeTests.Judged.Close or EdgeTests.Judged.ErrorHere) counts[(int)judged]++;
            if (judged is EdgeTests.Judged.Same or EdgeTests.Judged.Close) continue;
            string what = $"={formula}: Excel {there}, here {Book.Show(here)}";
            lines.Add($"{judged}{(forUse ? " for use" : "")}\t{what}");
            if (!forUse && judged != EdgeTests.Judged.ErrorHere) continue;
            if (differ.ContainsKey(formula)) listed.Add(formula);
            else unexpected.Add(what);
        }
        if (Environment.GetEnvironmentVariable("LIST_DIFFERENCES") is { Length: > 0 } wanted) File.WriteAllLines(wanted + "." + file, lines);
        T.Note($"{cases.Count} formulas, {asked} answers of Excel's: {counts[0]} the same to fifteen figures, {counts[1]} close; {usable} given for use, of which {listed.Count} differ for a listed reason; " +
               $"not Excel's and not for use: {counts[(int)EdgeTests.Judged.OtherError]} another error, {counts[(int)EdgeTests.Judged.NotCalculated]} not calculated here, " +
               $"{counts[(int)EdgeTests.Judged.Viewing]} a value where Excel has an error, {counts[(int)EdgeTests.Judged.Other]} another value.");
        T.True(unexpected.Count == 0, $"{unexpected.Count} answers are not Excel's: " + string.Join("; ", unexpected.Take(12)));
        T.True(listed.Count == differ.Count, "listed as different and not so: " + string.Join("; ", differ.Keys.Where(f => !listed.Contains(f))));
        foreach (var (what, there) in most) T.True(counts[(int)what] <= there, $"{what}: {counts[(int)what]} answers that are not for use are not Excel's, where there were {there}");
    }
}
