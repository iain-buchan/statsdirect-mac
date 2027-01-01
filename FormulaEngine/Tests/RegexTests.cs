using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// Regular expressions: the reader of patterns (ExcelPattern), REGEXTEST, REGEXEXTRACT, REGEXREPLACE, and a lookup by
/// a pattern (match mode 3 of XLOOKUP and XMATCH).
///
/// reference-regex.txt holds recorded answers for some 13,800 made-up patterns, each in a made-up text, by
/// ECMAScript's grammar with some of PCRE2's constructs, and the letters that are one letter where capitals are set
/// aside. The first two tests hold the reader to them: which patterns are read at all, and where every match and every
/// group starts and ends. Where PCRE2 has another rule, which is Excel's (a repeat of a word's edge, [] in a pattern,
/// a second look where nothing was found to stand), the rule is what is tested. Excel's own answers are in
/// excel-edges.txt (EdgeTests); these are to be replaced by Excel's. The three functions are for viewing only.
/// </summary>
static class RegexTests
{
    public static void All()
    {
        T.Run("regular expressions, beside recorded answers", Beside);
        T.Run("regular expressions: letters that are one letter where capitals are set aside", Letters);
        T.Run("regular expressions in formulas", InFormulas);
        T.Run("regular expressions: what is not calculated", NotCalculated);
    }

    static IEnumerable<JsonElement> Reference()
    {
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "reference-regex.txt")))
        {
            using var doc = JsonDocument.Parse(line);
            yield return doc.RootElement.Clone();
        }
    }

    static string Shown(string s)
    {
        var text = new StringBuilder();
        foreach (char c in s)
            if (c is < ' ' or > '~') text.Append(@"\u").Append(((int)c).ToString("x4")); else text.Append(c);
        return text.ToString();
    }

    /// <summary>
    /// In a soup of characters, what the recorded answers are known to have otherwise, where .NET does as PCRE2: a
    /// repeat of a group (which may match nothing), and a reference back to a group.
    /// </summary>
    static readonly Regex KnownDifference = new(@"\)[*+?{]|\\[1-9k]");

    /// <summary>In square brackets the recorded answers take \W for all but ASCII's letters, digits and _; outside them, and to PCRE2 everywhere, it is by Unicode.</summary>
    static readonly Regex NotWordInBrackets = new(@"\[[^\]]*\\W");

    /// <summary>What PCRE2 refuses and the recorded answers do not: a repeat of a word's edge, and [] before a ], which PCRE2 reads as a set with ] in it.</summary>
    static readonly Regex Refused = new(@"(?<!\\)(?:\\\\)*\\[bB](?:[*+?]|\{ ?\d* ?(?:, ?\d* ?)?\})|\[\]");

    static void Beside()
    {
        int full = 0, starts = 0, reading = 0, unread = 0, gaveUp = 0, refused = 0;
        var wrong = new List<string>();
        foreach (var row in Reference())
        {
            string kind = row[0].GetString()!;
            if (kind == "f") continue;
            string pattern = row[1].GetString()!, text = row[2].GetString()!;
            var there = row[3];
            var re = ExcelPattern.Of(pattern);
            if (re == null && there.ValueKind != JsonValueKind.Null && Refused.IsMatch(pattern)) { refused++; continue; }
            if ((re == null) != (there.ValueKind == JsonValueKind.Null))
            {
                wrong.Add($"{Shown(pattern)} is {(re == null ? "read there and not here" : "read here and not there")}");
                continue;
            }
            if (re == null) { unread++; continue; }
            bool everything = kind == "g";
            if (!everything && (kind == "w" || KnownDifference.IsMatch(pattern))) { reading++; continue; }
            if (NotWordInBrackets.IsMatch(pattern) && !System.Text.Ascii.IsValid(text)) { reading++; continue; }
            // The recorded answers go on from the next character where a match is empty; PCRE2 looks there once more.
            var here = re.All(text, twice: false);
            if (here == null) { gaveUp++; continue; }
            var a = new StringBuilder();
            foreach (int[] m in here) a.Append('[').AppendJoin(',', everything ? m : m[..2]).Append(']');
            var b = new StringBuilder();
            foreach (var m in there.EnumerateArray())
                b.Append('[').AppendJoin(',', m.EnumerateArray().Take(everything ? int.MaxValue : 2).Select(x => x.GetInt32())).Append(']');
            if (a.ToString() != b.ToString()) wrong.Add($"{Shown(pattern)} in \"{Shown(text)}\": there {b}, here {a}");
            if (everything) full++; else starts++;
        }
        T.Note($"{full} patterns from a grammar the same in every match and group; {starts} soups of characters the same in every match's start and end; " +
               $"{reading} read by both and not compared further (known differences); {unread} read by neither; {refused} refused here as PCRE2 refuses them; {gaveUp} given up as too slow.");
        if (Environment.GetEnvironmentVariable("REGEX_DIFFERENCES") is { Length: > 0 } file) File.WriteAllLines(file, wrong);
        T.True(wrong.Count == 0, $"{wrong.Count} differ: " + string.Join("; ", wrong.Take(8)));
        T.True(full > 5000 && starts > 1500 && unread > 2000, "the reference holds enough of each kind");
        T.True(gaveUp <= 3, "hardly any made-up pattern is too slow");
    }

    /// <summary>
    /// Every letter of the first 65,536 that Unicode's simple folding takes for the same letter as another, where
    /// capitals are set aside, is the same here, alone and in square brackets; and no letter is the same as one that it
    /// keeps apart (.NET's own capitals and small letters are tried).
    /// </summary>
    static void Letters()
    {
        var sets = new Dictionary<char, char[]>();
        var relations = new Dictionary<char, char[]>();
        foreach (var row in Reference())
        {
            if (row[0].GetString() != "f") continue;
            char[] members = [.. row[1].EnumerateArray().Select(x => (char)x.GetInt32())];
            char[] related = [.. row[2].EnumerateArray().Select(x => (char)x.GetInt32())];
            foreach (char c in members) { sets[c] = members; relations[c] = related; }
        }
        // A letter newer than .NET's tables of letters: the recorded ones may be of a later Unicode.
        static bool Newer(char c) => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.OtherNotAssigned;
        int together = 0, apart = 0, newer = 0;
        var wrong = new List<string>();
        for (int code = 0; code < 0x10000; code++)
        {
            if (code is >= 0xD800 and <= 0xDFFF) continue;
            char c = (char)code;
            char[] same = sets.TryGetValue(c, out var members) ? members : [c];
            var others = new HashSet<char>(relations.TryGetValue(c, out var related) ? related : []);
            foreach (char m in same) { others.Add(char.ToUpperInvariant(m)); others.Add(char.ToLowerInvariant(m)); }
            others.ExceptWith(same);
            if (same.Length == 1 && others.Count == 0) continue;
            if (Newer(c)) { newer++; continue; }
            string letter = $"\\x{{{code:x}}}";
            var alone = ExcelPattern.Of("(?i)^" + letter + "$");
            var inside = ExcelPattern.Of("(?i)^[" + letter + "]$");
            var outside = ExcelPattern.Of("(?i)^[^" + letter + "]$");
            if (alone == null || inside == null || outside == null) { wrong.Add($"U+{code:X4} is not read"); continue; }
            foreach (char d in same)
            {
                if (Newer(d)) continue;
                together++;
                if (alone.Test(d.ToString()) != true || inside.Test(d.ToString()) != true || outside.Test(d.ToString()) != false)
                    wrong.Add($"U+{code:X4} and U+{(int)d:X4} are one letter there and two here");
            }
            foreach (char d in others)
            {
                apart++;
                if (alone.Test(d.ToString()) != false || inside.Test(d.ToString()) != false || outside.Test(d.ToString()) != true)
                    wrong.Add($"U+{code:X4} and U+{(int)d:X4} are two letters there and one here");
            }
        }
        T.Note($"{sets.Values.Distinct().Count()} sets of letters: {together} pairs the same, {apart} pairs kept apart; {newer} letters newer than .NET's tables left out.");
        if (Environment.GetEnvironmentVariable("REGEX_LETTERS") is { Length: > 0 } file) File.WriteAllLines(file, wrong);
        T.True(wrong.Count == 0, $"{wrong.Count} differ: " + string.Join("; ", wrong.Take(10)));
        T.True(together > 2500 && apart > 100 && newer < 40, "the reference holds the letters");
    }

    static void InFormulas()
    {
        var b = new Book();
        b.Set("A1", "apple pie").Set("A2", "Banana").Set("A3", "cherry 42").Set("A4", 42).Set("B1", 10).Set("B2", 20).Set("B3", 30).Set("B4", 40);
        (string At, string Formula, object Expected, string What)[] cases =
        [
            ("D1", "=REGEXTEST(\"apple pie\",\"^a.*e$\")", true, "a whole text"),
            ("D2", "=REGEXTEST(\"Apple\",\"apple\")", false, "capitals count"),
            ("D3", "=REGEXTEST(\"Apple\",\"apple\",1)", true, "capitals set aside"),
            ("D4", "=REGEXTEST(\"x\u0663\",\"\\d\")", true, "a digit of another writing is a digit"),
            ("D5", "=REGEXTEST(\"caf\u00e9\",\"^\\w+$\")", true, "a letter with an accent is a letter of a word"),
            ("D6", "=REGEXTEST(A4,\"^\\d\\d$\")", true, "a number is read as its text"),
            ("D7", "=REGEXTEST(\"a\",\"a\",2)", ErrorCode.Value, "a case sensitivity other than 0 and 1"),
            ("D8", "=REGEXEXTRACT(\"tel 555-1234\",\"\\d{3}-\\d{4}\")", "555-1234", "the first match"),
            ("D9", "=REGEXEXTRACT(\"abc\",\"x\")", ErrorCode.NA, "no match"),
            ("D10", "=REGEXEXTRACT(\"abc\",\"b\",3)", ErrorCode.Value, "a mode other than 0, 1 and 2"),
            ("D11", "=REGEXREPLACE(\"John Smith\",\"(\\w+) (\\w+)\",\"$2, $1\")", "Smith, John", "groups in the replacement"),
            ("D12", "=REGEXREPLACE(\"a1b22\",\"\\d+\",\"#\")", "a#b#", "every match"),
            ("D13", "=REGEXREPLACE(\"a1b22\",\"\\d+\",\"#\",2)", "a1b#", "the second match"),
            ("D14", "=REGEXREPLACE(\"a1b22\",\"\\d+\",\"#\",-2)", "a#b22", "the second match from the end"),
            ("D15", "=REGEXREPLACE(\"a1b22\",\"\\d+\",\"#\",3)", "a1b22", "a match that is not there"),
            ("D16", "=REGEXREPLACE(\"ab\",\"(b)\",\"$$1\")", "a$1", "two dollars are one"),
            ("D17", "=REGEXREPLACE(\"ab\",\"(b)\",\"${1}0\")", "ab0", "a group in braces"),
            ("D18", "=REGEXREPLACE(\"x\",\"x\",REPT(\"ab\",16384))", ErrorCode.Value, "a result longer than a cell holds"),
            ("D19", "=XMATCH(\"^c\",A1:A4,3)", 3.0, "the place of the first text the pattern is found in"),
            ("D20", "=XMATCH(\"a\",A1:A4,3,-1)", 2.0, "from the end"),
            ("D21", "=XLOOKUP(\"an+a$\",A1:A4,B1:B4,,3)", 20.0, "a lookup by a pattern"),
            ("D22", "=XLOOKUP(\"^\\d+$\",A1:A4,B1:B4,,3)", 40.0, "a number is read as its text"),
            ("D23", "=XLOOKUP(\"z\",A1:A4,B1:B4,\"none\",3)", "none", "nothing found"),
            ("D24", "=XMATCH(\"a\",A1:A4,3,2)", ErrorCode.Value, "a search by halving takes no pattern"),
        ];
        foreach (var (at, formula, _, _) in cases) b.F(at, formula);
        b.F("F1", "=REGEXEXTRACT(\"a1b22c333\",\"\\d+\",1)");
        b.F("F2", "=REGEXEXTRACT(\"2024-05-17\",\"(\\d+)-(\\d+)-(\\d+)\",2)");
        b.F("F4", "=REGEXTEST(A1:A3,\"an\")");
        b.F("G4", "=REGEXEXTRACT(A1:A3,\"[a-z]+\",1)");
        b.F("H4", "=REGEXREPLACE(A1:A3,\"[aeiou]\",\"\")");
        b.Calc();

        foreach (var (at, _, expected, what) in cases)
        {
            switch (expected)
            {
                case bool flag: b.Logical(at, flag, what); break;
                case string text: b.Text(at, text, what); break;
                case double number: b.Number(at, number, what); break;
                case ErrorCode error: b.Error(at, error, what); break;
            }
            T.True(!b.Usable(at), what + ": for viewing only");
        }
        string[] numbers = ["1", "22", "333"], parts = ["2024", "05", "17"];
        for (int i = 0; i < 3; i++)
        {
            string column = ((char)('F' + i)).ToString();
            b.Text(column + "1", numbers[i], "every match, in a row");
            b.Text(column + "2", parts[i], "the groups of the first match, in a row, as text");
            T.True(!b.Usable(column + "1") && !b.Usable(column + "2"), "rows of matches: for viewing only");
        }
        bool[] found = [false, true, false];
        string[] first = ["apple", "anana", "cherry"], without = ["ppl p", "Bnn", "chrry 42"];
        for (int i = 0; i < 3; i++)
        {
            b.Logical("F" + (4 + i), found[i], "a test of each text of a column");
            b.Text("G" + (4 + i), first[i], "of each text of a column, the first of its matches");
            b.Text("H" + (4 + i), without[i], "a replacement in each text of a column");
        }
        T.Same(b.W.NotCalculated.Count, 0, "all of it is calculated");
    }

    static void NotCalculated()
    {
        var b = new Book();
        b.Set("A1", "apple").Set("A2", "banana");
        b.F("C1", "=REGEXTEST(\"aa\",\"a++\")");
        b.Calc();
        b.Error("C1", ErrorCode.Unsupported, "a pattern of PCRE2 beyond the part read here");
        T.True(b.W.NotCalculated.Contains(ExcelPattern.Beyond), "the workbook says why: " + string.Join("; ", b.W.NotCalculated));

        b = new Book();
        b.F("C1", "=REGEXEXTRACT(\"\U0001F600a\",\"a\")").F("C2", "=REGEXREPLACE(\"a\",\"a\",\"\U0001F600\")");
        b.Calc();
        b.Error("C1", ErrorCode.Unsupported, "text with a character beyond the first 65,536");
        T.True(b.W.NotCalculated.Contains(ExcelPattern.Wide), "the workbook says why: " + string.Join("; ", b.W.NotCalculated));
        b.Text("C2", "\U0001F600", "such a character in the replacement alone is no search");

        b = new Book();
        b.Set("A1", "apple").Set("A2", "banana");
        b.F("C1", "=XMATCH(\"(?>a)\",A1:A2,3)").F("C2", "=XLOOKUP(\"a++\",A1:A2,A1:A2,\"none\",3)");
        b.Calc();
        b.Error("C1", ErrorCode.Unsupported, "a lookup by a pattern beyond the part read here");
        b.Error("C2", ErrorCode.Unsupported, "and no answer for nothing found in its place");
        T.True(b.W.NotCalculated.Contains(ExcelPattern.Beyond), "the workbook says why: " + string.Join("; ", b.W.NotCalculated));

        // A search that would run for minutes is given up after half a second.
        b = new Book();
        b.F("C1", "=REGEXTEST(REPT(\"a\",60)&\"c\",\"^(a|aa)+$\")").F("C2", "=REGEXTEST(\"aaa\",\"^(a|aa)+$\")");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        b.Calc();
        clock.Stop();
        b.Error("C1", ErrorCode.Unsupported, "a search that takes too long");
        T.True(b.W.NotCalculated.Contains(ExcelPattern.TooSlow), "the workbook says why: " + string.Join("; ", b.W.NotCalculated));
        T.True(clock.Elapsed.TotalSeconds < 5 * T.Slower, $"given up in good time ({clock.Elapsed.TotalSeconds:0.0} s)");
        b.Error("C2", ErrorCode.Unsupported, "the pattern is remembered as slow");

        // What a file saved for such a formula stays, for viewing only.
        b = new Book();
        b.Saved("C1", "REGEXTEST(\"aa\",\"a++\")", Value.Bool(true));
        b.Calc();
        b.Logical("C1", true, "the saved result of a formula that is not calculated stays");
        T.True(!b.Usable("C1"), "and is for viewing only");
    }
}
