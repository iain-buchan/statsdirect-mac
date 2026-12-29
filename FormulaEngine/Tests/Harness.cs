using System.Globalization;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>A failed expectation. The test it belongs to stops there.</summary>
sealed class Failed(string message) : Exception(message);

/// <summary>The test run: no test framework, so that it builds without the network.</summary>
static class T
{
    public static int Passed, FailedCount, Checks;
    /// <summary>The functions whose results the tests compare with a reference, by name.</summary>
    public static readonly SortedSet<string> Covered = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The largest relative difference from a reference value seen, by group.</summary>
    public static readonly SortedDictionary<string, double> Largest = [];
    /// <summary>With FORMULA_SHOW_EACH set, every difference from a reference value is written out, not the largest of each group alone.</summary>
    static readonly bool ShowEach = Environment.GetEnvironmentVariable("FORMULA_SHOW_EACH") is { Length: > 0 };
    static string group = "";
    /// <summary>With FORMULA_TEST_ONLY set, only the tests whose names hold that text are run: for finding a fault.</summary>
    static readonly string? Only = Environment.GetEnvironmentVariable("FORMULA_TEST_ONLY") is { Length: > 0 } only ? only : null;

    /// <summary>With FORMULA_TEST_PART=2/6 set, every sixth test is run, from the second on: six programs beside one another run them all.</summary>
    static readonly (int This, int Of) Part = Environment.GetEnvironmentVariable("FORMULA_TEST_PART") is { Length: > 0 } part && part.Split('/') is [var a, var b]
        ? (int.Parse(a, CultureInfo.InvariantCulture) - 1, int.Parse(b, CultureInfo.InvariantCulture)) : (0, 1);
    public static bool InParts => Part.Of > 1;
    static int asked;
    /// <summary>With FORMULA_TEST_TIMES set, how long each test took is written out.</summary>
    static readonly bool Times = Environment.GetEnvironmentVariable("FORMULA_TEST_TIMES") is { Length: > 0 };

    /// <summary>The limits of time in the tests are for a computer that has nothing else to do. FORMULA_TEST_SLOWER=6 gives six times as long, for GitHub's.</summary>
    public static readonly double Slower = double.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_SLOWER"), NumberStyles.Float, CultureInfo.InvariantCulture, out double times) && times > 1 ? times : 1;

    /// <summary>With FORMULA_TEST_STOP set, the run ends at the first test that fails, and the tests that take a second or more come last (faults.py).</summary>
    static readonly bool Stop = Environment.GetEnvironmentVariable("FORMULA_TEST_STOP") is { Length: > 0 };
    static readonly List<(string Name, Action Body)> later = [];

    /// <summary>A test that takes a second or more.</summary>
    public static void RunLong(string name, Action body)
    {
        if (Stop) later.Add((name, body)); else Run(name, body);
    }

    /// <summary>The long tests, where they were put off.</summary>
    public static void RunLater()
    {
        foreach (var (name, body) in later) Run(name, body);
    }

    /// <summary>With FORMULA_TEST_EVERY set, a comparison that fails is written out and its test goes on, to see every one of them at once.</summary>
    static readonly bool Every = Environment.GetEnvironmentVariable("FORMULA_TEST_EVERY") is { Length: > 0 };
    static int faults;

    static void Fail(string what)
    {
        if (!Every) throw new Failed(what);
        faults++;
        Console.WriteLine("  fault  " + what);
    }

    public static void Run(string name, Action body)
    {
        if (Only != null && !name.Contains(Only, StringComparison.OrdinalIgnoreCase)) return;
        if (asked++ % Part.Of != Part.This) return;
        group = name;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            faults = 0;
            body();
            if (faults > 0) throw new Failed(faults + " comparisons");
            Passed++;
            if (Times) Console.WriteLine($"TIME {clock.Elapsed.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture)}  {name}");
        }
        catch (Exception e)
        {
            FailedCount++;
            Console.WriteLine($"FAIL  {name}: {(e is Failed ? e.Message : e.ToString())}");
            if (Stop) Environment.Exit(1);
        }
    }

    /// <summary>Says that the test compares these functions (names separated by spaces) with a reference.</summary>
    public static void Covers(string names)
    {
        foreach (string name in names.Split(' ', StringSplitOptions.RemoveEmptyEntries)) Covered.Add(name);
    }

    /// <summary>A line for the record of the run, under the tests.</summary>
    public static void Note(string text) => Console.WriteLine("      " + text);

    public static void True(bool condition, string what)
    {
        Checks++;
        if (!condition) Fail(what);
    }

    public static void Same<TValue>(TValue actual, TValue expected, string what)
    {
        Checks++;
        if (!EqualityComparer<TValue>.Default.Equals(actual, expected)) Fail($"{what}: expected {expected}, got {actual}");
    }

    /// <summary>A number against its reference, to a share of the reference (or of 1 when the reference is 0).</summary>
    public static void Near(double actual, double expected, double tolerance, string what)
    {
        Checks++;
        double scale = expected == 0 ? 1 : Math.Abs(expected);
        double difference = Math.Abs(actual - expected) / scale;
        if (ShowEach) Console.WriteLine($"    {difference.ToString("0.0E+00", CultureInfo.InvariantCulture),9}  {what}");
        if (!(difference <= tolerance)) Fail($"{what}: expected {expected:R}, got {actual:R} (relative difference {difference:E2})");
        if (!Largest.TryGetValue(group, out double worst) || difference > worst) Largest[group] = difference;
    }
}

/// <summary>The values R wrote (reference.R), and the data they were worked out from.</summary>
static class Reference
{
    static readonly Dictionary<string, double> values = new(StringComparer.Ordinal);
    public static readonly List<double> X = [], Y = [];
    public static readonly List<string> G = [];
    public static readonly List<double> K = [];

    public static void Load(string folder)
    {
        foreach (string line in File.ReadLines(Path.Combine(folder, "reference.tsv")))
        {
            int tab = line.IndexOf('\t');
            if (tab > 0) values[line[..tab]] = double.Parse(line[(tab + 1)..], CultureInfo.InvariantCulture);
        }
        foreach (string line in File.ReadLines(Path.Combine(folder, "reference-data.tsv")).Skip(1))
        {
            string[] parts = line.Split('\t');
            if (parts.Length < 4) continue;
            X.Add(double.Parse(parts[0], CultureInfo.InvariantCulture));
            Y.Add(double.Parse(parts[1], CultureInfo.InvariantCulture));
            G.Add(parts[2]);
            K.Add(double.Parse(parts[3], CultureInfo.InvariantCulture));
        }
    }

    public static double Get(string key) => values.TryGetValue(key, out double v) ? v : throw new Failed($"no reference value named {key}");
    public static int Count => values.Count;
}

/// <summary>A workbook with one worksheet, addressed the way a person writes cells.</summary>
sealed class Book
{
    public readonly Workbook W = new();
    public readonly Sheet S;

    /// <summary>The worksheet has no hidden rows and no filter, and the engine is told so: SUBTOTAL and AGGREGATE answer.</summary>
    public Book() { S = W.AddSheet("Sheet1"); S.SetHiddenRows([], false); }

    public static (int Row, int Col) At(string a1)
    {
        int i = 0, col = 0;
        while (i < a1.Length && char.IsLetter(a1[i])) col = col * 26 + (char.ToUpperInvariant(a1[i++]) - 'A' + 1);
        return (int.Parse(a1.AsSpan(i), CultureInfo.InvariantCulture) - 1, col - 1);
    }

    public Book Set(string a1, double number, Sheet? sheet = null) { var (r, c) = At(a1); (sheet ?? S).SetNumber(r, c, number); return this; }
    public Book Set(string a1, string text, Sheet? sheet = null) { var (r, c) = At(a1); (sheet ?? S).SetText(r, c, text); return this; }
    public Book Set(string a1, bool value, Sheet? sheet = null) { var (r, c) = At(a1); (sheet ?? S).SetBoolean(r, c, value); return this; }
    public Book Clear(string a1, Sheet? sheet = null) { var (r, c) = At(a1); (sheet ?? S).Clear(r, c); return this; }
    public Book F(string a1, string formula, Sheet? sheet = null) { var (r, c) = At(a1); (sheet ?? S).SetFormula(r, c, formula); return this; }

    /// <summary>A formula as a file holds it, with the result the file saved.</summary>
    public Book Saved(string a1, string formula, Value saved, bool held = false, Sheet? sheet = null)
    {
        var (r, c) = At(a1);
        (sheet ?? S).LoadFormula(r, c, formula, saved, hasSaved: true, held);
        return this;
    }

    public int Calc() => W.Recalculate();

    public Value V(string a1, Sheet? sheet = null) { var (r, c) = At(a1); return (sheet ?? S).GetValue(r, c); }
    public CellState State(string a1, Sheet? sheet = null) { var (r, c) = At(a1); return (sheet ?? S).GetState(r, c); }
    public bool Usable(string a1, Sheet? sheet = null) { var (r, c) = At(a1); return (sheet ?? S).IsUsable(r, c); }

    /// <summary>The value of a formula put into a spare cell and calculated.</summary>
    public Value Eval(string formula, string at = "Z100")
    {
        F(at, formula);
        Calc();
        return V(at);
    }

    public void Number(string a1, double expected, string? what = null)
    {
        Value v = V(a1);
        T.True(v.IsNumber, $"{what ?? a1}: expected the number {expected:R}, got {Show(v)}");
        T.True(v.Number == expected, $"{what ?? a1}: expected {expected:R}, got {v.Number:R}");
    }

    public void Near(string a1, double expected, double tolerance = 1e-12, string? what = null)
    {
        Value v = V(a1);
        T.True(v.IsNumber, $"{what ?? a1}: expected a number near {expected:R}, got {Show(v)}");
        T.Near(v.Number, expected, tolerance, what ?? a1);
    }

    public void Text(string a1, string expected, string? what = null)
    {
        Value v = V(a1);
        T.True(v.IsText && v.Text == expected, $"{what ?? a1}: expected the text \"{expected}\", got {Show(v)}");
    }

    public void Logical(string a1, bool expected, string? what = null)
    {
        Value v = V(a1);
        T.True(v.IsBoolean && v.Boolean == expected, $"{what ?? a1}: expected {(expected ? "TRUE" : "FALSE")}, got {Show(v)}");
    }

    public void Error(string a1, ErrorCode expected, string? what = null)
    {
        Value v = V(a1);
        T.True(v.IsError && v.Error == expected, $"{what ?? a1}: expected {Value.ErrorText(expected)}, got {Show(v)}");
    }

    public void Empty(string a1, string? what = null)
    {
        Value v = V(a1);
        T.True(v.IsEmpty, $"{what ?? a1}: expected an empty cell, got {Show(v)}");
    }

    public static string Show(Value v) => v.Kind switch
    {
        ValueKind.Empty => "an empty cell",
        ValueKind.Number => "the number " + v.Number.ToString("R", CultureInfo.InvariantCulture),
        ValueKind.Text => "the text \"" + v.Text + "\"",
        ValueKind.Boolean => v.Boolean ? "TRUE" : "FALSE",
        ValueKind.Error => Value.ErrorText(v.Error),
        _ => v.ToString(),
    };

    // ---- one formula, one answer ----

    int next;

    string Spare() => "AZ" + (1000 + next++ * 50);

    public void IsNumber(string formula, double expected)
    {
        string at = Spare();
        Eval(formula, at);
        Number(at, expected, formula);
    }

    public void IsNear(string formula, double expected, double tolerance = 1e-12)
    {
        string at = Spare();
        Eval(formula, at);
        Near(at, expected, tolerance, formula);
    }

    public void IsText(string formula, string expected)
    {
        string at = Spare();
        Eval(formula, at);
        Text(at, expected, formula);
    }

    public void IsLogical(string formula, bool expected)
    {
        string at = Spare();
        Eval(formula, at);
        Logical(at, expected, formula);
    }

    public void IsError(string formula, ErrorCode expected)
    {
        string at = Spare();
        Eval(formula, at);
        Error(at, expected, formula);
    }
}
