using System.Globalization;
using System.Text.Json;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// FORECAST.ETS, FORECAST.ETS.CONFINT, FORECAST.ETS.SEASONALITY and FORECAST.ETS.STAT (ExcelEts, Functions.Ets.cs).
///
/// reference-ets.txt holds recorded answers of the four functions for made-up series and timelines: timelines even
/// and uneven, of dates a month apart, with times twice, points left out, cells without a number and in another order;
/// series with and without a season, short and long. The first test puts each into a worksheet and holds the engine
/// to every answer. The second works answers out by hand for series that leave no doubt (a straight line, a season of
/// two). Excel's own answers for some of them are in excel-edges.txt (EdgeTests); the recorded ones are to be replaced
/// by Excel's. R has no function that does the same: the four functions are for viewing only.
/// </summary>
static class EtsTests
{
    public static void All()
    {
        T.RunLong("FORECAST.ETS and its companions, beside recorded answers", Beside);
        T.Run("FORECAST.ETS in formulas", InFormulas);
        T.Run("FORECAST.ETS: what is not calculated", NotCalculated);
    }

    /// <summary>The long series of reference-ets.txt, which gives the numbers they are made from: whole numbers and halves, the same on any computer.</summary>
    static double[] Recipe(int n, int seed, double start, double slope, int p, int amp, int noise)
    {
        uint s = (uint)seed;
        double Next()
        {
            s += 0x6D2B79F5;
            uint t = (s ^ (s >> 15)) * (1 | s);
            t = (t + (t ^ (t >> 7)) * (61 | t)) ^ t;
            return (t ^ (t >> 14)) / 4294967296.0;
        }
        var pattern = new double[p];
        for (int j = 0; j < p; j++) pattern[j] = Math.Floor(Next() * (amp + 1));
        var y = new double[n];
        for (int i = 0; i < n; i++) y[i] = start + slope * i + pattern[i % p] + Math.Floor(Next() * (noise + 1));
        return y;
    }

    static void Put(Sheet sheet, int row, int col, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Number: sheet.SetNumber(row, col, value.GetDouble()); break;
            case JsonValueKind.String: sheet.SetText(row, col, value.GetString()!); break;
            case JsonValueKind.True: sheet.SetBoolean(row, col, true); break;
            case JsonValueKind.False: sheet.SetBoolean(row, col, false); break;
        }
    }

    static string Shown(in Value v) => v.Kind switch
    {
        ValueKind.Number => v.Number.ToString("R", CultureInfo.InvariantCulture),
        ValueKind.Error => v.Error switch { ErrorCode.Num => "#NUM!", ErrorCode.Div0 => "#DIV/0!", ErrorCode.NA => "#N/A", ErrorCode.Value => "#VALUE!", ErrorCode.Unsupported => "not calculated", _ => v.Error.ToString() },
        _ => v.Kind.ToString(),
    };

    /// <summary>
    /// The lines of four short series with a value that is no number. Excel measures the step of a timeline between the
    /// times that have a number (excel-edges.txt), and so does this engine; the recorded answers count every time.
    /// </summary>
    static readonly int[] StepOtherwise = [523, 791, 1103, 1645];

    static void Beside()
    {
        int cases = 0, same = 0, near = 0, nearIntervals = 0, errors = 0, leftAlone = 0, seasons = 0, longest = 0;
        double widest = 0;
        var wrong = new List<string>();
        int line = 0;
        foreach (string text in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "reference-ets.txt")))
        {
            line++;
            if (StepOtherwise.Contains(line)) continue;
            using var json = JsonDocument.Parse(text);
            var row = json.RootElement;
            var b = new Book();
            var sheet = b.S;
            int n;
            // the values in column B, the timeline in column A
            if (row[0].ValueKind == JsonValueKind.Object)
            {
                var g = row[0].GetProperty("g");
                var y = Recipe(g[0].GetInt32(), g[1].GetInt32(), g[2].GetDouble(), g[3].GetDouble(), g[4].GetInt32(), g[5].GetInt32(), g[6].GetInt32());
                n = y.Length;
                for (int i = 0; i < n; i++) sheet.SetNumber(i, 1, y[i]);
            }
            else
            {
                n = row[0].GetArrayLength();
                for (int i = 0; i < n; i++) Put(sheet, i, 1, row[0][i]);
            }
            if (row[1].ValueKind == JsonValueKind.Object)
            {
                var r = row[1].GetProperty("r");
                double from = r[0].GetDouble(), step = r[1].GetDouble();
                T.True(r[2].GetInt32() == n, "as many times as values");
                for (int i = 0; i < n; i++) sheet.SetNumber(i, 0, from + i * step);
            }
            else
            {
                T.True(row[1].GetArrayLength() == n, "as many times as values");
                for (int i = 0; i < n; i++) Put(sheet, i, 0, row[1][i]);
            }
            longest = Math.Max(longest, n);
            // season, completion, aggregation and level in D1:D4, the targets in column E
            for (int k = 0; k < 3; k++) sheet.SetNumber(k, 3, row[2 + k].GetDouble());
            sheet.SetNumber(3, 3, row[6].GetDouble());
            var targets = row[5];
            for (int k = 0; k < targets.GetArrayLength(); k++) sheet.SetNumber(k, 4, targets[k].GetDouble());
            string ranges = $"B1:B{n},A1:A{n}";
            var there = row[7];
            var asked = new List<(int Row, int Col, JsonElement Expected, string What)>();
            sheet.SetFormula(0, 5, $"=FORECAST.ETS.SEASONALITY({ranges},D2,D3)");
            asked.Add((0, 5, there[0], "the season"));
            for (int k = 0; k < 8; k++)
            {
                if (there[1][k].ValueKind == JsonValueKind.Null) continue;
                sheet.SetFormula(k, 6, $"=FORECAST.ETS.STAT({ranges},{k + 1},D1,D2,D3)");
                asked.Add((k, 6, there[1][k], "statistic " + (k + 1)));
            }
            for (int k = 0; k < targets.GetArrayLength(); k++)
            {
                sheet.SetFormula(k, 7, $"=FORECAST.ETS(E{k + 1},{ranges},D1,D2,D3)");
                asked.Add((k, 7, there[2][k], "the forecast at " + targets[k].GetRawText()));
                sheet.SetFormula(k, 8, $"=FORECAST.ETS.CONFINT(E{k + 1},{ranges},D4,D1,D2,D3)");
                asked.Add((k, 8, there[3][k], "the interval at " + targets[k].GetRawText()));
            }
            b.Calc();
            cases++;
            if (there[0].ValueKind == JsonValueKind.Number && there[0].GetDouble() > 0) seasons++;
            foreach (var (r, c, expected, what) in asked)
            {
                Value here = sheet.GetValue(r, c);
                string want = expected.ValueKind == JsonValueKind.Number ? expected.GetRawText() : expected.GetString()!;
                bool ok;
                if (here.Error == ErrorCode.Unsupported)
                {
                    leftAlone++;
                    wrong.Add($"line {line}, {what}: there {want}, here not calculated ({string.Join("; ", b.W.NotCalculated)})");
                    continue;
                }
                if (expected.ValueKind == JsonValueKind.Number)
                {
                    double x = expected.GetDouble();
                    if (here.Kind == ValueKind.Number && BitConverter.DoubleToInt64Bits(here.Number + 0.0) == BitConverter.DoubleToInt64Bits(x + 0.0))
                    {
                        same++;
                        ok = true;
                    }
                    else if (here.Kind == ValueKind.Number && Math.Abs(here.Number - x) <= 1e-12 * Math.Max(Math.Abs(x), Math.Abs(here.Number)))
                    {
                        near++;
                        if (c == 8) nearIntervals++;
                        widest = Math.Max(widest, Math.Abs(here.Number - x) / Math.Max(Math.Abs(x), Math.Abs(here.Number)));
                        ok = true;
                    }
                    else ok = false;
                }
                else
                {
                    ok = here.Kind == ValueKind.Error && Shown(here) == want;
                    if (ok) errors++;
                }
                if (!ok) wrong.Add($"line {line} ({n} points), {what}: there {want}, here {Shown(here)}");
                T.True(!sheet.IsUsable(r, c), "for viewing only");
            }
        }
        T.Note($"{cases} series (the longest of {longest} points, {seasons} with a season found): {same} numbers the same to the last bit, " +
               $"{near} within 1E-12 of each other (the widest {widest:0.0E+00}; {nearIntervals} of them confidence intervals, whose normal quantile is StatsDirect's own), " +
               $"{errors} the same error; {leftAlone} not calculated here.");
        if (Environment.GetEnvironmentVariable("ETS_DIFFERENCES") is { Length: > 0 } file) File.WriteAllLines(file, wrong);
        T.True(wrong.Count == 0, $"{wrong.Count} differ: " + string.Join("; ", wrong.Take(6)));
        T.True(cases > 1500 && seasons > 500 && same + near > 20000 && errors > 2000 && longest >= 200000, "the reference holds enough of each kind");
    }

    static void InFormulas()
    {
        var b = new Book();
        // A straight line: A the times 1 to 5, B the values 10 to 50.
        for (int i = 0; i < 5; i++)
        {
            b.S.SetNumber(i, 0, i + 1);
            b.S.SetNumber(i, 1, 10 * (i + 1));
        }
        // A season of two on a rising line, twelve points: C the times, D the values.
        double[] two = [3, 5, 4, 6, 5, 7, 6, 8, 7, 9, 8, 10];
        for (int i = 0; i < 12; i++)
        {
            b.S.SetNumber(i, 2, i + 1);
            b.S.SetNumber(i, 3, two[i]);
        }
        // Six first days of a month from January 2024 (serial numbers), on a straight line: F and G.
        double[] months = [45292, 45323, 45352, 45383, 45413, 45444];
        for (int i = 0; i < 6; i++)
        {
            b.S.SetNumber(i, 5, months[i]);
            b.S.SetNumber(i, 6, 10 * (i + 1));
        }
        // An error in each range, the timeline's a row above the values': H and I.
        for (int i = 0; i < 5; i++)
        {
            b.S.SetNumber(i, 7, i + 1);
            b.S.SetNumber(i, 8, 10 * (i + 1));
        }
        b.F("H3", "=1/0").F("I4", "=NA()").F("I3", "=SQRT(-1)");
        const string Line = "B1:B5,A1:A5", Two = "D1:D12,C1:C12", Dates = "G1:G6,F1:F6";
        (string At, string Formula, object Expected, string What)[] cases =
        [
            ("K1", $"=FORECAST.ETS(6,{Line})", 60.0, "a straight line goes on"),
            ("K2", $"=FORECAST.ETS(7,{Line})", 70.0, "two steps on"),
            ("K3", $"=FORECAST.ETS(5.5,{Line})", 55.0, "half a step on"),
            ("K4", $"=FORECAST.ETS(1,{Line})", 10.0, "a time in the series: the model's value there"),
            ("K5", $"=FORECAST.ETS(0.5,{Line})", 5.0, "half a step before the first time"),
            ("K6", $"=FORECAST.ETS(0,{Line})", ErrorCode.Num, "a whole step before the first time"),
            ("K7", $"=FORECAST.ETS.CONFINT(6,{Line})", 0.0, "a line that fits has no interval"),
            ("K8", $"=FORECAST.ETS.CONFINT(5,{Line})", ErrorCode.Num, "no interval at the last time"),
            ("K9", $"=FORECAST.ETS.CONFINT(4.5,{Line})", ErrorCode.Num, "nor before it"),
            ("K10", $"=FORECAST.ETS.SEASONALITY({Line})", 0.0, "a line has no season"),
            ("K11", $"=FORECAST.ETS.STAT({Line},1)", 0.9, "alpha: the first of the table fits, and is taken"),
            ("K12", $"=FORECAST.ETS.STAT({Line},2)", 0.001, "beta"),
            ("K13", $"=FORECAST.ETS.STAT({Line},3)", 2.220446049250313e-16, "gamma, where there is no season"),
            ("K14", $"=FORECAST.ETS.STAT({Line},4)", 0.0, "no error: MASE"),
            ("K15", $"=FORECAST.ETS.STAT({Line},5)", 0.0, "SMAPE"),
            ("K16", $"=FORECAST.ETS.STAT({Line},6)", 0.0, "MAE"),
            ("K17", $"=FORECAST.ETS.STAT({Line},7)", 0.0, "RMSE"),
            ("K18", $"=FORECAST.ETS.STAT({Line},8)", 1.0, "the step of the timeline"),
            ("K19", $"=FORECAST.ETS.SEASONALITY({Two})", 2.0, "a season of two is found"),
            ("K20", $"=FORECAST.ETS(13,{Two})", 9.0, "and goes on: the low one"),
            ("K21", $"=FORECAST.ETS(14,{Two})", 11.0, "the high one"),
            ("K22", $"=FORECAST.ETS(13,{Two},2)", 9.0, "the same with the season given"),
            ("K23", $"=FORECAST.ETS.STAT({Two},3)", 0.001, "gamma, with a season"),
            ("K24", $"=FORECAST.ETS(45474,{Dates})", 70.0, "first days of months: the next one is one step on, whatever the month's length"),
            ("K25", $"=FORECAST.ETS(45505,{Dates})", 80.0, "and the one after"),
            ("K26", $"=FORECAST.ETS.STAT({Dates},8)", 31.0, "the step, in days: the commonest length of a month here"),
            // errors, in the order they are met
            ("L1", "=FORECAST.ETS(6,B1:B4,A1:A5)", ErrorCode.NA, "more times than values"),
            ("L2", "=FORECAST.ETS(6,B1,A1)", ErrorCode.Div0, "one point"),
            ("L3", "=FORECAST.ETS(6,{1,2,3},{5,5,5})", ErrorCode.Num, "one time, three times over"),
            ("L4", "=FORECAST.ETS(6,{1,2,3},{1,2,5})", ErrorCode.Num, "steps of no one length"),
            ("L5", "=FORECAST.ETS(9,{1,2,3,4,5},{1,2,3,4,8})", ErrorCode.Num, "more than three steps in ten without a value"),
            ("L6", "=FORECAST.ETS(9,{1,2,3,4},{1,2,3,1E12})", ErrorCode.Num, "a million million steps without a value: the same rule"),
            ("L7", $"=FORECAST.ETS(6,{Line},8785)", ErrorCode.Num, "a season longer than 8784"),
            ("L8", $"=FORECAST.ETS(6,{Line},8784)", 60.0, "8784 is allowed; too long for this series, it is set aside"),
            ("L9", $"=FORECAST.ETS(6,{Line},1.5)", ErrorCode.Num, "a season that is no whole number"),
            ("L10", $"=FORECAST.ETS(6,{Line},1,2)", ErrorCode.Num, "completion is 0 or 1"),
            ("L11", $"=FORECAST.ETS(6,{Line},1,1,8)", ErrorCode.Num, "aggregation is 1 to 7"),
            ("L12", $"=FORECAST.ETS(6,{Line},1,1,0)", ErrorCode.Num, "and not 0"),
            ("L13", $"=FORECAST.ETS.CONFINT(6,{Line},1)", ErrorCode.Num, "a level of 1"),
            ("L14", $"=FORECAST.ETS.CONFINT(6,{Line},-0.1)", ErrorCode.Num, "a level below nothing"),
            ("L15", $"=FORECAST.ETS.STAT({Line},0)", ErrorCode.Num, "no statistic 0"),
            ("L16", $"=FORECAST.ETS.STAT({Line},9)", ErrorCode.Num, "nor 9"),
            ("L17", $"=FORECAST.ETS.STAT({Line},2.5)", ErrorCode.Num, "nor 2.5"),
            ("L18", "=FORECAST.ETS(6,I1:I5,H1:H5)", ErrorCode.Div0, "errors in cells: the first by rows, the timeline's before the values' in its row"),
            ("L19", "=FORECAST.ETS(6,I1:I5,A1:A5)", ErrorCode.Num, "the first of the values'"),
            ("L20", "=FORECAST.ETS(6,I1:I5,H1:H5,8785)", ErrorCode.Num, "a season that is refused comes before an error in a cell"),
            ("L21", "=FORECAST.ETS(6,1/0,A1:A5,8785)", ErrorCode.Div0, "but an error written as the argument comes first"),
            ("L22", "=FORECAST.ETS(\"x\",1/0,A1:A5)", ErrorCode.Value, "and of two such, the first"),
            ("L23", $"=FORECAST.ETS(6,{Line},\"x\")", ErrorCode.Value, "text for a season"),
            ("L24", $"=FORECAST.ETS(6,{Line},1,1,\"x\")", ErrorCode.Value, "text for an aggregation, before a season is looked at"),
            // times twice, put together
            ("M1", "=FORECAST.ETS(5,{1,3,2,4,3,5,4,6},{1,1,2,2,3,3,4,4})", 6.0, "two values at each time: their average (2, 3, 4, 5)"),
            ("M2", "=FORECAST.ETS(5,{1,3,2,4,3,5,4,6},{1,1,2,2,3,3,4,4},1,1,7)", 12.0, "their sum (4, 6, 8, 10)"),
            ("M3", "=FORECAST.ETS(5,{1,3,2,4,3,5,4,6},{1,1,2,2,3,3,4,4},1,1,2)", 2.0, "how many"),
            ("M4", "=FORECAST.ETS(5,{1,3,2,4,3,5,4,6},{1,1,2,2,3,3,4,4},1,1,4)", 7.0, "the larger (3, 4, 5, 6)"),
            ("M5", "=FORECAST.ETS(5,{1,3,2,4,3,5,4,6},{1,1,2,2,3,3,4,4},1,1,6)", 5.0, "the smaller (1, 2, 3, 4)"),
            ("M6", "=FORECAST.ETS(5,{1,3,2,4,3,5,4,6},{1,1,2,2,3,3,4,4},1,1,5)", 6.0, "the median"),
            ("M7", "=FORECAST.ETS(6,{10,\"a\",30,TRUE,50},{1,2,3,4,5},1,1,3)", 1.0, "counting whatever is there: one at each time"),
            ("M8", "=FORECAST.ETS(6,{10,\"a\",30,TRUE,50},{1,2,3,4,5})", 60.0, "two values in five that are no numbers: the step is from 1 to 3 to 5"),
            // a point left out, and a value left out
            ("N1", "=FORECAST.ETS(9,{10,20,40,50,60,70,80},{1,2,4,5,6,7,8})", 90.0, "a time left out is filled in between its neighbours"),
            ("N2", "=FORECAST.ETS(8,{50,10,30,20,40,60,70},{5,1,3,2,4,6,7})", 80.0, "the points in any order"),
            ("N3", "=FORECAST.ETS(TRUE,{10,20,30,40,50},{1,2,3,4,5})", 10.0, "a logical value for a target is 1"),
            ("N4", "=FORECAST.ETS(\"6\",{10,20,30,40,50},{1,2,3,4,5})", 60.0, "text that is a number, too"),
            ("N5", "=FORECAST.ETS(6,{10,20,30,40,50},{1,2,3,4,5},,,)", 60.0, "arguments left out between commas"),
        ];
        foreach (var (at, formula, _, _) in cases) b.F(at, formula);
        // Mid-month between two first days: in proportion to the month's days (15 of July's 31).
        b.F("O1", $"=FORECAST.ETS(45489,{Dates})");
        // A value left out in the cells themselves.
        for (int i = 0; i < 7; i++)
        {
            b.S.SetNumber(i, 16, i + 1);
            if (i != 2) b.S.SetNumber(i, 17, 10 * (i + 1));
        }
        b.F("O2", "=FORECAST.ETS(8,R1:R7,Q1:Q7)").F("O3", "=FORECAST.ETS(8,R1:R7,Q1:Q7,1,0)");
        // Whole columns and whole rows: only their used part is read. On another worksheet with more rows in use
        // (a cell far down), and values across its row 20 with their times in row 21.
        var other = b.W.AddSheet("Other");
        for (int i = 0; i < 5; i++)
        {
            other.SetNumber(i, 1, 10 * (i + 1));
            other.SetNumber(19, 3 + i, 10 * (i + 1));
            other.SetNumber(20, 3 + i, i + 1);
        }
        other.SetNumber(399, 9, 1);
        b.F("O4", "=FORECAST.ETS(6,B:B,A:A)").F("O5", "=FORECAST.ETS(6,Other!B:B,A:A)").F("O6", "=FORECAST.ETS(6,Other!20:20,Other!21:21)");
        b.F("O7", "=FORECAST.ETS(6,Other!B1:B1048576,A:A)").F("O8", "=FORECAST.ETS(6,Other!B1:B1048575,A:A)").F("O9", "=FORECAST.ETS(6,B:B,Other!A:A)");
        b.F("O10", "=FORECAST.ETS.STAT(Other!D20:XFD20,Other!D21:XFD21,8)").F("O11", "=FORECAST.ETS(6,Other!D20:H20,A1:A5)").F("O12", "=FORECAST.ETS(6,OFFSET(B1,0,0,1048576,1),A:A)");
        b.Calc();
        (string At, object Expected, string What)[] whole =
        [
            ("O4", 60.0, "whole columns"), ("O5", 60.0, "one of another worksheet, with more rows in use"), ("O6", 60.0, "whole rows"),
            ("O7", 60.0, "a column written out in full"), ("O8", ErrorCode.NA, "one cell short of a column: not as many values as times"),
            ("O9", ErrorCode.Div0, "a timeline with nothing in it"), ("O10", 1.0, "the rest of two rows"),
            ("O11", 60.0, "a row of values with a column of times: one by one"), ("O12", 60.0, "a column made by OFFSET"),
        ];
        foreach (var (at, expected, what) in whole)
        {
            switch (expected)
            {
                case double x: b.Number(at, x, what); break;
                case ErrorCode e: b.Error(at, e, what); break;
            }
            T.True(!b.Usable(at), what + ": for viewing only");
        }
        foreach (var (at, _, expected, what) in cases)
        {
            switch (expected)
            {
                case double x: b.Number(at, x, what); break;
                case ErrorCode e: b.Error(at, e, what); break;
            }
            T.True(!b.Usable(at), what + ": for viewing only");
        }
        b.Near("O1", 70 + 10 * 15 / 31.0, 1e-13, "half way through a month");
        b.Number("O2", 80, "an empty cell among the values is filled in between its neighbours");
        T.True(b.V("O3").Kind == ValueKind.Number && b.V("O3").Number != 80, "or counted as nothing, when that is asked for: another forecast");
    }

    static void NotCalculated()
    {
        var b = new Book();
        for (int i = 0; i < 5; i++)
        {
            b.S.SetNumber(i, 0, i + 1);
            b.S.SetNumber(i, 1, 10 * (i + 1));
        }
        (string At, string Formula, string Why)[] cases =
        [
            ("D1", "=FORECAST.ETS({6,7},B1:B5,A1:A5)", "several values where a function takes one"),
            ("D2", "=FORECAST.ETS(6,B1:B5,A1:A5,{2,3})", "several values where a function takes one"),
            ("D3", "=FORECAST.ETS(7,{1,2,3;4,5,6},{1,2;3,4;5,6})", "values and a timeline of different shapes"),
            ("D4", "=FORECAST.ETS(6,{1,2,3},{-9E307,0,9E307})", ExcelEts.TooWide),
            ("D5", "=FORECAST.ETS.CONFINT(1E9,B1:B5,A1:A5)", ExcelEts.TooFar),
            ("D6", "=FORECAST.ETS(6,{1E200,2E200,3E200,4E200,5E200},A1:A5)", ExcelEts.TooLarge),
        ];
        foreach (var (at, formula, why) in cases)
        {
            var one = new Book();
            for (int i = 0; i < 5; i++)
            {
                one.S.SetNumber(i, 0, i + 1);
                one.S.SetNumber(i, 1, 10 * (i + 1));
            }
            one.F(at, formula);
            one.Calc();
            one.Error(at, ErrorCode.Unsupported, why);
            T.True(one.W.NotCalculated.Contains(why), $"the workbook says why ({why}): " + string.Join("; ", one.W.NotCalculated));
            T.True(!one.Usable(at), "and nothing usable comes of it");
        }
        // The same answers one at a time are calculated.
        b.F("E1", "=FORECAST.ETS(6,B1:B5,A1:A5)").F("E2", "=FORECAST.ETS.CONFINT(1E7,B1:B5,A1:A5)").F("E3", "=FORECAST.ETS(6,{1E99,2E99,3E99,4E99,5E99},A1:A5)");
        b.Calc();
        b.Number("E1", 60, "one target");
        b.Number("E2", 0, "ten million steps ahead, for a line that fits");
        b.Near("E3", 6e99, 1e85, "values as large as 1E99");

        // Blocks of seventeen whole columns each, with the last row in use: more cells to read than an array may have.
        var large = new Book();
        large.S.SetNumber(Sheet.MaxRows - 1, 0, 1);
        large.F("AJ1", "=FORECAST.ETS(6,A:Q,R:AH)");
        large.Calc();
        large.Error("AJ1", ErrorCode.Unsupported, "more cells than an array may have");
        T.True(large.W.NotCalculated.Contains(ArrayValue.TooLarge), "the workbook says why: " + string.Join("; ", large.W.NotCalculated));

        // A timeline of fifty thousand steps of fifty thousand lengths, none like another: sorting them out would
        // take minutes. Given up in good time.
        var slow = new Book();
        double t = 0;
        for (int i = 0; i < 50000; i++)
        {
            t += 1 + i * 1e-3;
            slow.S.SetNumber(i, 0, t);
            slow.S.SetNumber(i, 1, i % 7);
        }
        slow.F("D1", "=FORECAST.ETS(1E9,B1:B50000,A1:A50000)");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        slow.Calc();
        clock.Stop();
        slow.Error("D1", ErrorCode.Unsupported, "a timeline that takes too long");
        T.True(slow.W.NotCalculated.Contains(ExcelEts.TooSlow), "the workbook says why: " + string.Join("; ", slow.W.NotCalculated));
        T.True(clock.Elapsed.TotalSeconds < 10 * T.Slower, $"given up in good time ({clock.Elapsed.TotalSeconds:0.0} s)");
    }
}
