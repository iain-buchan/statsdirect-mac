using System.Text.Json;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// The order of text, and when two texts are the same (TextOrder).
///
/// excel-text.txt holds Excel's answers for 451 texts, each against each, in order, to COUNTIF, MATCH, XMATCH, UNIQUE,
/// SORT and EXACT, and against 23 patterns; for 2,162 characters beside the character they are a form of (a wide Ａ
/// and A, ² and 2); and for the capital and the small letter of the 2,795 letters that have one. The first test holds
/// TextOrder to it, the second the formulas. The others are of which answers are sure, and which are for viewing only
/// because Excel elsewhere may order the texts otherwise.
/// </summary>
static class TextOrderTests
{
    public static void All()
    {
        T.Run("the order of text, each text against each, beside Excel's answers", Beside);
        T.Run("text in formulas beside Excel's answers: COUNTIF, patterns, lookups, UNIQUE, SEARCH, capitals", AsExcel);
        T.Run("which rows a doubt about two texts counts in, and texts that are nearly TRUE, a number or nothing", Besides);
        T.Run("the order of text in formulas: what is the same, and which answers are sure", InFormulas);
        T.Run("the order of text: exact lookups in a long column, by its index and without", LongColumn);
        T.RunLong("the order of text: what it costs", Cost);
    }

    /// <summary>What the order costs, beside the comparison by character codes that the engine made before.</summary>
    static void Cost()
    {
        const int n = 200_000;
        uint seed = 12345;
        uint Next() => (seed = seed * 1664525 + 1013904223) >> 8;
        string[] syllables = ["an", "ber", "co", "da", "el", "fi", "go", "ha", "in", "jo", "ka", "lu", "ma", "ne", "or", "pe", "qui", "ra", "so", "te"];
        string[] accented = ["án", "bér", "çõ", "dä", "èl", "fï", "gø", "hå", "íñ", "jö"];
        var plain = new string[n];
        var other = new string[n];
        for (int i = 0; i < n; i++)
        {
            string name = syllables[Next() % 20] + syllables[Next() % 20] + syllables[Next() % 20] + " " + Next() % 1000;
            plain[i] = (Next() & 1) == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];
            other[i] = accented[Next() % 10] + name;
        }
        Comparison<string> here = TextOrder.Compare, before = StringComparer.OrdinalIgnoreCase.Compare;
        double Time(string[] texts, Comparison<string> order)
        {
            double best = double.MaxValue;
            for (int run = 0; run < 3; run++)
            {
                var copy = (string[])texts.Clone();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Array.Sort(copy, order);
                best = Math.Min(best, clock.Elapsed.TotalMilliseconds);
                if (run > 0) continue;
                bool inOrder = true;
                for (int i = 1; i < copy.Length; i++) inOrder &= order(copy[i - 1], copy[i]) <= 0;
                T.True(inOrder, "the sorted texts are in order");
            }
            return best;
        }
        double plainHere = Time(plain, here), plainBefore = Time(plain, before), otherHere = Time(other, here), otherBefore = Time(other, before);
        T.Note($"sorting {n} made-up names: of plain letters and digits in {plainHere:0} ms (by character codes, as before, {plainBefore:0} ms); " +
               $"each with accented letters in {otherHere:0} ms (by character codes {otherBefore:0} ms)");
        T.True(plainHere < 20 * plainBefore + 500, $"the order of plain text costs no more than twenty times a comparison by codes ({plainHere:0} ms, {plainBefore:0} ms)");
    }

        /// <summary>One text of Excel's list: its order against each text, what the functions gave for it, and which patterns it fits.</summary>
    sealed record Told(string Text, string Signs, string[] Answers, string Fits);

    static (List<string> Patterns, List<Told> Texts, List<(int Code, string[] Cases)> Letters, List<(string A, string B, string Same)> Characters) Excel()
    {
        static string Text(string json) => JsonSerializer.Deserialize<string>(json)!;
        var patterns = new List<string>();
        var texts = new List<Told>();
        var letters = new List<(int, string[])>();
        var characters = new List<(string, string, string)>();
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "excel-text.txt")))
        {
            string[] p = line.Split('\t');
            switch (p[0])
            {
                case "pattern": patterns.AddRange(p[1..].Select(Text)); break;
                case "text": texts.Add(new Told(Text(p[1]), p[2], p[3..11], p[11])); break;
                case "letter": letters.Add((Convert.ToInt32(p[1], 16), [Text(p[2]), Text(p[3]), Text(p[4])])); break;
                case "same": characters.Add((Text(p[1]), Text(p[2]), p[3])); break;
            }
        }
        T.True(patterns.Count == 23 && texts.Count > 440 && letters.Count > 2700 && characters.Count > 2100, "the list was read");
        return (patterns, texts, letters, characters);
    }

    static string Shown(string s) => JsonSerializer.Serialize(s);

    static void Beside()
    {
        T.True(TextOrder.Linguistic, "the system's language data is there (without it, text beyond ASCII is ordered by character codes)");
        T.True(TextOrder.PlaceOf('\t') == 0 && TextOrder.PlaceOf('\u007f') == 0 && TextOrder.PlaceOf('é') == 0, "no character but printable ASCII has a place in the table");
        var texts = Excel().Texts;
        int n = texts.Count;
        long pairs = 0, unsure = 0;
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
            {
                // The sign says how the other text stands to this one.
                string a = texts[j].Text, b = texts[i].Text;
                int before = Value.Unsure, c = TextOrder.Compare(a, b);
                bool sure = Value.Unsure == before;
                Value.Unsure = before;
                char here = c > 0 ? '<' : c < 0 ? '>' : '=', there = texts[i].Signs[j];
                pairs++;
                if (!sure) unsure++;
                T.True(here == there, $"{Shown(a)} and {Shown(b)}: {there} in Excel, {here} here");
                bool same = TextOrder.SameKey(a) == TextOrder.SameKey(b);
                // The key passes over what the order passes over, also at the end of a text.
                T.True(same == (there == '=') || (same && TextOrder.SameInDoubt(a, b)), $"the key of {Shown(a)} and of {Shown(b)}: the same here {same}, {there} in Excel");
                T.True(TextOrder.Criteria.Equals(a, b) == same && (!same || TextOrder.Criteria.GetHashCode(a) == TextOrder.Criteria.GetHashCode(b)),
                    $"the table of keys agrees with the key for {Shown(a)} and {Shown(b)}");
                if (here == '=') T.True(TextOrder.Hash(a) == TextOrder.Hash(b), $"one number for {Shown(a)} and {Shown(b)}, which the order has equal");
            }
        T.Note($"{n} texts, each against each: {pairs} pairs, all as Excel has them; {unsure} for viewing only.");
    }

    /// <summary>What Excel was asked besides: a criterion in wide letters is TRUE itself, and a character of no width makes it text; ² is no digit; those of other scripts are.</summary>
    static void Besides()
    {
        var w = new Book();
        w.Set("A1", "\uff34RUE").F("A2", "=TRUE").Set("A3", "TRUE\u200b").Set("A4", "1\u00b2").Set("A5", "12").Set("A6", 12);
        w.IsNumber("=COUNTIF(A1:A3,A1)", 1); w.IsNumber("=COUNTIF(A4,A4)", 1); w.IsNumber("=COUNTIF(A5:A6,A4)", 1); w.IsNumber("=COUNTIF(A4,A5)", 0); w.IsNumber("=COUNTIF(A5:A6,A5)", 2);
        w.Set("B1", "\u200b").Set("B2", "").Set("B3", "\u0661").Set("B4", 1);
        w.IsNumber("=COUNTBLANK(B1:B2)", 1); w.IsNumber("=COUNTIF(B1:B2,\"\")", 1); w.IsError("=COUNTIF(B3:B4,1)", ErrorCode.Unsupported);

        // A doubt counts by the row it is in, whichever test is written first.
        w.Set("C1", "x\u00ady").Set("C2", "xy").Set("C3", "xy").Set("D1", 1).Set("D2", 2).Set("D3", 2).Set("E1", "text").Set("E2", 5).Set("E3", 6);
        w.F("G1", "=COUNTIFS(C1:C3,\"xy\",D1:D3,2)").F("G2", "=COUNTIFS(D1:D3,2,C1:C3,\"xy\")").F("G3", "=COUNTIFS(C1:C3,\"xy\",D1:D3,1)").F("G4", "=COUNTIFS(C1:C3,\"<>xy\",D1:D3,1)");
        w.F("G5", "=COUNTIFS(C1:C3,\"<>xy\",D1:D3,2)").F("G6", "=SUMIF(C1:C3,\"xy\",E1:E3)").F("G7", "=SUMIF(C1:C3,\"xy\",D1:D3)").F("G8", "=SUMIFS(E1:E3,C1:C3,\"xy\",D1:D3,\"<3\")").F("G9", "=COUNTIF(C1:C3,\"xy\")").Calc();
        foreach (var (at, x, usable) in ((string, double, bool)[])[("G1", 2, true), ("G2", 2, true), ("G3", 1, false), ("G4", 0, false), ("G5", 0, true), ("G6", 11, true), ("G7", 5, false), ("G8", 11, true), ("G9", 3, false)])
        {
            w.Number(at, x);
            T.True(w.Usable(at) == usable, $"{at}: {(usable ? "for use" : "for viewing only")}");
        }
    }

    static void AsExcel()
    {
        var (patterns, texts, letters, characters) = Excel();
        int n = texts.Count;
        var b = new Book();
        var s = b.S;
        for (int i = 0; i < n; i++) s.SetText(i, 0, texts[i].Text);
        for (int j = 0; j < patterns.Count; j++) s.SetText(j, 1, patterns[j]);
        string all = $"$A$1:$A${n}";
        string[] formulas =
        [
            $"=COUNTIF({all},A#)", $"=MATCH(A#,{all},0)", $"=XMATCH(A#,UNIQUE({all}))", $"=COUNTIF({all},\"<\"&A#)", $"=INDEX(SORT({all}),#)",
            $"=SUMPRODUCT(--EXACT({all},A#))", $"=XMATCH(A#,{all},0)", "=UPPER(A#)&\"|\"&LOWER(A#)&\"|\"&PROPER(A#)&\"|\"&LEN(A#)",
        ];
        string[] ofCharacters =
        [
            "=C#=D#", "=COUNTIF(C#,D#)", "=COUNTIF(C#,\"*\"&D#)", "=COUNTIF(E#,\"*\"&D#&\"*\")", "=IFERROR(SEARCH(D#,E#),0)", "=IFERROR(MATCH(D#,C#:C#,0),0)", "=IFERROR(MATCH(\"*\"&D#,C#:C#,0),0)",
            "=IFERROR(XMATCH(D#,C#:C#,0),0)", "=COUNTIF(D#,\"*\"&C#)", "=IFERROR(SEARCH(C#,D#),0)", "=IFERROR(XMATCH(\"*\"&D#,C#:C#,2),0)",
        ];
        const int First = 10;
        void Ask(string[] list, int count, int column)
        {
            for (int k = 0; k < list.Length; k++)
                for (int i = 0; i < count; i++) s.SetFormula(i, column + k, list[k].Replace("#", (i + 1).ToString()), FormulaKind.Ordinary);
        }
        Ask(formulas, n, First);
        int fits = First + formulas.Length, cases = fits + patterns.Count, same = cases + 3;
        for (int j = 0; j < patterns.Count; j++)
            for (int i = 0; i < n; i++) s.SetFormula(i, fits + j, $"=COUNTIF($A{i + 1},$B${j + 1})", FormulaKind.Ordinary);
        for (int i = 0; i < letters.Count; i++) s.SetText(i, 5, char.ConvertFromUtf32(letters[i].Code));
        Ask(["=UPPER(F#)", "=LOWER(F#)", "=PROPER(F#)"], letters.Count, cases);
        for (int i = 0; i < characters.Count; i++) { s.SetText(i, 2, characters[i].A); s.SetText(i, 3, characters[i].B); s.SetText(i, 4, "x" + characters[i].A + "y"); }
        Ask(ofCharacters, characters.Count, same);
        b.Calc();

        int asked = 0, used = 0, notCalculated = 0, viewing = 0;
        var wrong = new List<string>();
        void Held(int row, int col, string there, string what)
        {
            asked++;
            Value here = s.GetValue(row, col);
            bool alike = there[0] switch
            {
                '"' => (here.IsText || here.IsEmpty) && here.ToString() == JsonSerializer.Deserialize<string>(there),
                '#' => here.IsError && Value.ErrorText(here.Error) == there,
                _ => here.IsNumber ? here.Number == double.Parse(there) : here.IsBoolean && here.Boolean == (there == "1"),
            };
            if (s.IsUsable(row, col)) { used++; if (!alike) wrong.Add($"{what}: {there} in Excel, {Book.Show(here)} here"); }
            else if (here.Error == ErrorCode.Unsupported) notCalculated++;
            else if (!alike) viewing++;
        }
        for (int i = 0; i < n; i++)
        {
            for (int k = 0; k < formulas.Length; k++) Held(i, First + k, texts[i].Answers[k], $"{formulas[k].Replace("#", (i + 1).ToString())} for {Shown(texts[i].Text)}");
            for (int j = 0; j < patterns.Count; j++) Held(i, fits + j, texts[i].Fits[j].ToString(), $"{Shown(texts[i].Text)} against the pattern {Shown(patterns[j])}");
        }
        for (int i = 0; i < letters.Count; i++)
            for (int k = 0; k < 3; k++) Held(i, cases + k, Shown(letters[i].Cases[k]), $"{(k == 0 ? "UPPER" : k == 1 ? "LOWER" : "PROPER")} of U+{letters[i].Code:X4}");
        for (int i = 0; i < characters.Count; i++)
            for (int k = 0; k < ofCharacters.Length; k++)
            {
                Value here = s.GetValue(i, same + k);
                bool yes = here.IsBoolean ? here.Boolean : here.IsNumber && here.Number != 0;
                asked++;
                if (s.IsUsable(i, same + k)) used++;
                if (yes == (characters[i].Same[k] == '1')) continue;
                if (here.Error == ErrorCode.Unsupported) notCalculated++;
                else if (here.IsError || !s.IsUsable(i, same + k)) viewing++;
                else wrong.Add($"{ofCharacters[k]} for {Shown(characters[i].A)} and {Shown(characters[i].B)}: {characters[i].Same[k]} in Excel, {Book.Show(here)} here");
            }
        T.Note($"{asked} formulas: {used} for use, all but {wrong.Count} as Excel has them; {notCalculated} not calculated, {viewing} for viewing only and not Excel's.");
        T.True(wrong.Count == 0, $"{wrong.Count} answers for use are not Excel's: " + string.Join("; ", wrong.Take(12)));
        // Keep the Mac display checks above. Compare each eligible answer with
        // the second desktop as well, including misses and SEARCH positions.
        int wi = 0, ci = 0, protectedDifferences = 0;
        void Windows(int row, int column, int expected)
        {
            var here = s.GetValue(row, column);
            bool matches = here.IsBoolean ? (here.Boolean ? 1 : 0) == expected : here.IsNumber && here.Number == expected;
            if (!matches && !here.IsError) protectedDifferences++;
            T.True(matches || !s.IsUsable(row, column),
                $"Windows row {row + 1}, column {column + 1}: {expected} there, {Book.Show(here)} here");
        }
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "excel-windows-text.txt")))
        {
            if (line.StartsWith('#')) continue;
            string[] p = line.Split('\t');
            if (p[0] == "text")
            {
                Windows(wi, First, int.Parse(p[1]));
                Windows(wi, First + 1, int.Parse(p[2]));
                Windows(wi, First + 3, int.Parse(p[3]));
                Windows(wi, First + 6, int.Parse(p[4]));
                T.True(p[5].Length == patterns.Count, "one Windows answer per pattern");
                for (int j = 0; j < patterns.Count; j++) Windows(wi, fits + j, p[5][j] - '0');
                wi++;
            }
            else
            {
                T.True(p[0] == "same" && p[1].Length == ofCharacters.Length, "Windows character answers");
                for (int j = 0; j < ofCharacters.Length; j++) Windows(ci, same + j, p[1][j] - '0');
                ci++;
            }
        }
        T.True(wi == n && ci == characters.Count, "both desktops answered the whole panel");
        // Of the former 39,177 usable answers exactly 11,570 differ in Windows
        // Excel. No further loss of usable answers or increase in errors.
        T.True(protectedDifferences >= 11_570 && used >= 39_177 - 11_570 && notCalculated <= 226 && viewing <= 2198,
            $"text safeguards ({used} for use, {protectedDifferences} protected Windows differences, {notCalculated} not calculated, {viewing} otherwise than Mac Excel)");
    }

    static void InFormulas()
    {
        var b = new Book();
        (string At, string Formula, object Expected, bool Sure, string What)[] cases =
        [
            ("A1", "=\"é\"<\"f\"", true, true, "é comes before f"),
            ("A2", "=\"Zoë\">\"Zoe\"", true, true, "a letter with an accent comes after the letter"),
            ("A3", "=\"É\"=\"é\"", true, true, "= without regard to case, beyond ASCII too"),
            ("A4", "=\"é\"=\"e\"", false, true, "= with regard to accents"),
            ("A5", "=\"straße\"=\"STRASSE\"", true, true, "ß is ss"),
            ("A6", "=\"apple\"<\"Banana\"", true, true, "letters of ASCII"),
            ("A7", "=\"a1\"<\"ab\"", true, true, "a digit before a letter"),
            ("A8", "=\"ab\"<\"abc\"", true, true, "the start of a text before the text"),
            ("A9", "=\"O'Brien\"<\"Smith\"", true, true, "decided at letters before any sign"),
            ("A10", "=\"A-101\"<\"A-2\"", true, true, "the same sign in both, decided at digits"),
            ("A11", "=\"co-op\"=\"coop\"", false, true, "a hyphen makes another text"),
            ("A12", "=\"co-op\"<>\"coop\"", true, true, "<> is not an order either"),
            ("A13", "=\"a b\"<\"ab\"", true, true, "a space before a letter"),
            // The order of these is that of en-US; Excel may have them otherwise.
            ("B1", "=\"_\"<\"a\"", true, false, "a sign against a letter"),
            ("B2", "=\"a-b\"<\"ab\"", true, false, "a hyphen against a letter"),
            ("B3", "=\"A-101\"<\"A1\"", true, false, "a hyphen against a digit"),
            ("B4", "=\"a 1\"<\"a1\"", true, false, "a space against a digit"),
            ("B5", "=\"it's\"<\"its\"", true, false, "an apostrophe against a letter"),
            ("B6", "=\"£5\"<\"€5\"", true, false, "signs beyond ASCII"),
            ("B7", "=\"日本\">\"中\"", true, false, "writing other than Latin, Greek and Cyrillic"),
            ("B8", "=\"a-b\"<=\"a-b\"", true, true, "the same text is not an order of two"),
        ];
        foreach (var (at, formula, _, _, _) in cases) b.F(at, formula);
        // Sorting, a lookup that is not exact, and a test in order: sure with words, for viewing only where a sign decides.
        b.Set("D1", "pear").Set("D2", "Apple").Set("D3", "cherry").Set("D4", "éclair").Set("D5", "banana");
        b.Set("E1", "x-ray").Set("E2", "xray").Set("E3", "x_ray").Set("E4", "x ray").Set("E5", "X-RAY");
        b.F("G1", "=SORT(D1:D5)");
        b.F("H1", "=SORT(E1:E5)");
        b.F("G7", "=MATCH(\"d\",SORT(D1:D5),1)");
        b.F("H7", "=MATCH(\"x-z\",SORT(E1:E5),1)");
        b.F("G8", "=COUNTIF(D1:D5,\">c\")");
        b.F("H8", "=COUNTIF(E1:E5,\">x-\")");
        b.F("G9", "=COUNTIF(E1:E5,\"x-ray\")");
        b.F("G10", "=MATCH(\"X-RAY\",E1:E5,0)");
        b.F("G11", "=SUM(LEN(UNIQUE(E1:E5)))");
        b.Calc();

        foreach (var (at, _, expected, sure, what) in cases)
        {
            b.Logical(at, (bool)expected, what);
            T.True(b.Usable(at) == sure, sure ? $"{what}: the answer may be used" : $"{what}: for viewing only, since Excel may order them otherwise");
        }
        string[] words = ["Apple", "banana", "cherry", "éclair", "pear"];
        for (int i = 0; i < 5; i++) { b.Text("G" + (i + 1), words[i], "words in order"); T.True(b.Usable("G" + (i + 1)), "words in order: may be used"); }
        // The order of en-US: a space, then _, then -, then letters; x-ray and X-RAY are equal and keep their turn.
        string[] signs = ["x ray", "x_ray", "x-ray", "X-RAY", "xray"];
        for (int i = 0; i < 5; i++) { b.Text("H" + (i + 1), signs[i], "texts with signs in order"); T.True(!b.Usable("H" + (i + 1)), "texts with signs in order: for viewing only"); }
        b.Number("G7", 3, "a lookup that is not exact among words");
        T.True(b.Usable("G7"), "a lookup that is not exact among words: may be used");
        b.Number("H7", 4, "a lookup that is not exact among texts with signs");
        T.True(!b.Usable("H7"), "a lookup that is not exact among texts with signs: for viewing only");
        b.Number("G8", 3, "a test in order among words (cherry, éclair, pear)");
        T.True(b.Usable("G8"), "a test in order among words: may be used");
        b.Number("H8", 3, "a test in order against a text with a sign (x-ray, X-RAY, xray)");
        T.True(!b.Usable("H8"), "a test in order against a text with a sign: for viewing only");
        b.Number("G9", 2, "a test for the same text with a sign");
        T.True(b.Usable("G9"), "a test for the same text: may be used, whatever signs it holds");
        b.Number("G10", 1, "an exact lookup of a text with a sign");
        T.True(b.Usable("G10"), "an exact lookup: may be used, whatever signs the texts hold");
        b.Number("G11", 19, "UNIQUE of texts with signs (four distinct texts, of 5, 4, 5 and 5 characters)");
        T.True(b.Usable("G11"), "UNIQUE: may be used, whatever signs the texts hold");

        // What the same means to each: =, COUNTIF, UNIQUE, exact lookups.
        var c = new Book();
        c.Set("A1", "straße").Set("A2", "STRASSE").Set("A3", "ﬁn").Set("A4", "fin").Set("A5", "é").Set("A6", "e\u0301").Set("A7", "Ａ").Set("A8", "a");
        c.F("C1", "=A1=A2").F("C2", "=COUNTIF(A1:A8,\"strasse\")").F("C3", "=MATCH(\"strasse\",A1:A8,0)").F("C4", "=XMATCH(\"strasse\",A1:A8)");
        c.F("D1", "=A3=A4").F("D2", "=COUNTIF(A1:A8,\"fin\")").F("D3", "=MATCH(\"ﬁn\",A1:A8,0)").F("D4", "=XMATCH(\"FIN\",A1:A8)");
        c.F("E1", "=A5=A6").F("E2", "=COUNTIF(A1:A8,A5)").F("E3", "=MATCH(A6,A1:A8,0)").F("E4", "=ROWS(UNIQUE(A5:A6))");
        c.F("F1", "=A7=A8").F("F2", "=COUNTIF(A1:A8,\"a\")").F("F3", "=XMATCH(\"a\",A1:A8)").F("F4", "=ROWS(UNIQUE(A7:A8))");
        c.Calc();
        c.Logical("C1", true, "ß is ss to =");
        c.Number("C2", 2, "ß is ss to COUNTIF");
        c.Number("C3", 2, "MATCH does not take ß for ss: STRASSE is the match");
        c.Number("C4", 1, "XMATCH takes ß for ss");
        c.Logical("D1", true, "the ligature ﬁ is fi to =");
        c.Number("D2", 2, "the ligature ﬁ is fi to COUNTIF");
        c.Number("D3", 3, "MATCH finds the ligature by itself");
        c.Number("D4", 3, "XMATCH takes the ligature for fi");
        c.Logical("E1", true, "é as one character and as e with an accent are the same to =");
        c.Number("E2", 2, "and to COUNTIF");
        c.Number("E3", 6, "an exact lookup tells the two spellings apart");
        c.Number("E4", 1, "UNIQUE takes them as one");
        c.Logical("F1", true, "a wide Ａ is A to =");
        c.Number("F2", 2, "a wide Ａ is A to COUNTIF");
        c.Number("F3", 7, "a wide Ａ is A to an exact lookup");
        c.Number("F4", 1, "and to UNIQUE");
    }

    /// <summary>
    /// A column long enough to be searched through its kept index (RangeCache.KeepFrom), with texts beyond ASCII among
    /// it. The same lookups in an array of the same values go without the index: the answers must be the same.
    /// </summary>
    static void LongColumn()
    {
        var b = new Book();
        string[] special = ["José", "JOSÉ", "Jose\u0301", "straße", "STRASSE", "Ａ", "a", "ﬁn", "FIN", "naïve", "x²", "X2", "a\u00adb", "ab", "Zoë"];
        int rows = 400;
        for (int r = 1; r <= rows; r++) b.Set("A" + r, r % 20 == 7 ? special[r / 20 % special.Length] : "name" + r % 150).Set("B" + r, r);
        string[] keys = ["name7", "NAME149", "José", "josé", "Jose\u0301", "jose", "straße", "strasse", "Strasse", "Ａ", "A", "ａ", "ﬁn", "fin", "naïve", "NAÏVE", "naive", "x²", "x2", "a\u00adb", "ab", "AB", "Zoë", "zoe", "nobody", "é"];
        for (int k = 0; k < keys.Length; k++)
        {
            b.Set("C" + (k + 1), keys[k]);
            b.F("D" + (k + 1), $"=IFERROR(MATCH(C{k + 1},$A$1:$A${rows},0),0)");
            b.F("E" + (k + 1), $"=IFERROR(MATCH(C{k + 1},$A$1:$A${rows}&\"\",0),0)");
            b.F("F" + (k + 1), $"=IFERROR(XMATCH(C{k + 1},$A$1:$A${rows}),0)");
            b.F("G" + (k + 1), $"=IFERROR(XMATCH(C{k + 1},$A$1:$A${rows}&\"\"),0)");
            b.F("H" + (k + 1), $"=COUNTIF($A$1:$A${rows},C{k + 1})");
            b.F("I" + (k + 1), $"=SUMIF($A$1:$A${rows},C{k + 1},$B$1:$B${rows})");
        }
        b.Calc();
        int found = 0;
        for (int k = 0; k < keys.Length; k++)
        {
            string what = JsonSerializer.Serialize(keys[k]);
            Value match = b.V("D" + (k + 1)), xmatch = b.V("F" + (k + 1)), count = b.V("H" + (k + 1));
            T.True(match.IsNumber && match.Number == b.V("E" + (k + 1)).Number, $"MATCH of {what} through the index ({Book.Show(match)}) and without ({Book.Show(b.V("E" + (k + 1)))})");
            T.True(xmatch.IsNumber && xmatch.Number == b.V("G" + (k + 1)).Number, $"XMATCH of {what} through the index ({Book.Show(xmatch)}) and without ({Book.Show(b.V("G" + (k + 1)))})");
            // COUNTIF and SUMIF through their tables of texts, against the key worked out here cell by cell.
            int cells = 0, rowSum = 0;
            for (int r = 1; r <= rows; r++)
                if (TextOrder.SameKey(b.V("A" + r).Text) == TextOrder.SameKey(keys[k])) { cells++; rowSum += r; }
            T.True(count.IsNumber && count.Number == cells, $"COUNTIF of {what} through its table ({Book.Show(count)}) and cell by cell ({cells})");
            T.True(b.V("I" + (k + 1)).IsNumber && b.V("I" + (k + 1)).Number == rowSum, $"SUMIF of {what} through its table ({Book.Show(b.V("I" + (k + 1)))}) and cell by cell ({rowSum})");
            if (match.Number > 0) found++;
            // Whatever an exact lookup finds is the same text to =, and of the key's length where MATCH found it.
            if (match.Number > 0)
            {
                string hit = b.V("A" + (int)match.Number).Text;
                T.True(TextOrder.Compare(hit, keys[k]) == 0 && hit.Length == keys[k].Length, $"MATCH of {what} found {JsonSerializer.Serialize(hit)}");
            }
        }
        T.True(found >= 15, $"most of the keys are found ({found} of {keys.Length})");
        // Places worked out by hand: row 7 is the first special text (José), row 27 JOSÉ, row 47 Jose with an accent after it.
        b.Number("D3", 7, "José is first at row 7");
        b.Number("D4", 7, "josé too");
        b.Number("D5", 47, "Jose with its accent as a character of its own is at row 47, and not the same to MATCH");
        b.Number("D6", 0, "jose without an accent is nowhere");
        b.Number("D7", 67, "straße is at row 67");
        b.Number("D8", 87, "strasse is STRASSE at row 87 to MATCH");
        b.Number("F8", 67, "and straße at row 67 to XMATCH");
        b.Number("F11", 107, "A is the wide Ａ at row 107 to XMATCH, before a at row 127");
    }
}
