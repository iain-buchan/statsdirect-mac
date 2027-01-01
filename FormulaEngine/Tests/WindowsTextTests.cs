using System.Diagnostics;
using System.Globalization;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// The micro sign (µ, U+00B5, the one in units) and the space that does not break (U+00A0), which Excel for Windows
/// orders and compares in a way of its own (TextOrder). The order here is one for both platforms. What either
/// character changes in Excel for Windows is for viewing only, and everything else about them stays for use.
/// </summary>
static class WindowsTextTests
{
    public static void All()
    {
        T.Run("µ and the space that does not break: nothing for use that Excel for Windows has otherwise", Asked);
        T.Run("µ and the space that does not break: units and names written in one way stay for use", Everyday);
        T.Run("µ and the space that does not break: a doubt counts in its own row alone, by an index and without", InRows);
        T.RunLong("µ in a long column of units: what the doubt costs", Cost);
    }

    /// <summary>
    /// What Excel for Windows 16.0 (build 20625, United Kingdom) answered on 29 December 2026, to the formulas typed and to
    /// the same formulas read from a file. A + before the answer: here it is the same, and for use.
    /// </summary>
    const string Answers = """
        - FALSE      =A1=A2
        - FALSE      =A6=A7
        - FALSE      =A9=A10
        - "other"    =SWITCH(A2,A1,"same","other")
        - 1          =SUMPRODUCT(--(A1:A5=A2))
        + FALSE      =EXACT(A1,A2)
        - 1          =COUNTIF(A1:A5,A1)
        - 1          =COUNTIF(A1:A5,A2)
        - 4          =COUNTIF(A1:A5,"<>"&A1)
        + 1          =COUNTIF(A1:A5,A3)
        - 1          =COUNTIF(A6:A8,A6)
        - 1          =COUNTIF(A6:A8,A7)
        - #N/A       =MATCH(A2,A1:A1,0)
        - #N/A       =MATCH(A6,A7:A7,0)
        - #N/A       =XMATCH(A2,A1:A1)
        - #N/A       =XMATCH(A6,A7:A7)
        - #N/A       =VLOOKUP(A6,A7:A7,1,FALSE)=A7
        - FALSE      =XLOOKUP(A6,A7:A7,A7:A7,"none")=A7
        - 2          =ROWS(UNIQUE(A1:A2))
        - 2          =ROWS(UNIQUE(A6:A7))
        - 2          =ROWS(GROUPBY(A1:A2,{1;1},SUM,0,0))
        - 2          =ROWS(GROUPBY(A6:A7,{1;1},SUM,0,0))
        - 0          =COUNTIF(A2,A11&"*")
        - 0          =COUNTIF(A1,A15&"*")
        - 0          =COUNTIF(A7,"a b*")
        - 0          =COUNTIF(A6,"a"&A12&"*")
        + 1          =COUNTIF(A7,"a?b")
        - #N/A       =MATCH("a b*",A7:A7,0)
        - #N/A       =XMATCH("a b*",A7:A7,2)
        - #VALUE!    =SEARCH(" ",A7)
        - #VALUE!    =SEARCH(A12,A6)
        - #VALUE!    =SEARCH(A11,A2)
        - #VALUE!    =SEARCH(A15,A1)
        + 3          =SEARCH("m",A9)
        - #VALUE!    =FIND(" ",A7)
        + TRUE       =SUBSTITUTE(A7," ","-")=A7
        + "none"     =TEXTBEFORE(A7," ",1,0,0,"none")
        + "none"     =TEXTBEFORE(A7," ",1,1,0,"none")
        + "none"     =TEXTAFTER(A2,A11,1,1,0,"none")
        + 1          =COLUMNS(TEXTSPLIT(A7," "))
        + 1          =COLUMNS(TEXTSPLIT(A7," ",,FALSE,1))
        - TRUE       =REGEXTEST(A7,"a\sb")
        - TRUE       =REGEXTEST(A2,A11,1)
        - TRUE       =A1<A3
        - TRUE       =A1<A4
        - TRUE       =A1<"zg"
        - TRUE       =A1<A5
        - TRUE       =A1<"ag"
        - TRUE       =A1<"9g"
        - TRUE       =A1<"0g"
        + FALSE      =A1<" g"
        - TRUE       =A1<"-g"
        - FALSE      =A1<"~g"
        - TRUE       =A1<A2
        - FALSE      =A1>A2
        + FALSE      =A2<A3
        + FALSE      =A2<"zg"
        - TRUE       ="a"&A11<"ab"
        + TRUE       ="a"&A11>"a"
        - FALSE      ="a"&A11>"a9"
        + TRUE       =A11&"a"<A11&"b"
        + TRUE       =A11&"a"=A11&"A"
        + TRUE       ="x"&A11<"y"&A11
        + TRUE       ="1 "&A1<"2 "&A3
        - TRUE       ="1 "&A1<"1 "&A3
        - FALSE      =A7<A6
        - TRUE       =A7>A6
        + TRUE       =A7<A8
        - FALSE      =A7<"a c"
        - TRUE       =A7<"a-b"
        - TRUE       =A7<"a_b"
        - TRUE       =A7<"a1"
        - FALSE      =A9<A10
        - TRUE       =A9>A10
        - TRUE       =A9<"5a"
        - TRUE       =A9<"50"
        + TRUE       =A9<"6"&A12&"mg"
        + TRUE       =A12<"a"
        - TRUE       =A12<"0"
        - FALSE      =A12<"-"
        - TRUE       =A12<"_"
        - TRUE       =A12<"~"
        + TRUE       =A12>""
        + TRUE       ="a"&A12>"a"
        + TRUE       ="a"&A12<"ab"
        - "1|5|3|4|2" =TEXTJOIN("|",TRUE,XMATCH(SORT(A1:A5),A1:A5))
        - "TRUE|TRUE|TRUE" =TEXTJOIN("|",TRUE,EXACT(SORT(A6:A8),A6:A8))
        - 2          =COUNTIF(A1:A5,"<m")
        - 3          =COUNTIF(A1:A5,">m")
        - 0          =COUNTIF(A6:A8,"<a b")
        - 2          =COUNTIF(A6:A8,">a b")
        - #VALUE!    =VALUE(A13)
        - #VALUE!    =A13+0
        + FALSE      =A13="12"
        - 0          =COUNTIF(A13,12)
        - 0          =COUNTIF(A13,"12")
        - #VALUE!    =VALUE(A12&"7")
        - #VALUE!    =VALUE(A14)
        - #VALUE!    =A14+0
        - #VALUE!    =NUMBERVALUE(A14)
        - 0          =COUNTIF(A14,1234)
        - #VALUE!    =SUM(--A14)
        - #VALUE!    =VALUE("5"&A12&"%")
        - #VALUE!    =DATEVALUE("1"&A12&"March"&A12&"2024")
        - #VALUE!    =TIMEVALUE("10:30"&A12&"AM")
        - #VALUE!    =VALUE("-"&A12&"5")
        + 3          =LEN(TRIM(A12&"a"&A12))
        + 1          =LEN(TRIM(A12))
        + 3          =LEN(CLEAN(A7))
        + 181        =UNICODE(UPPER(A11))
        + 181        =UNICODE(PROPER(A11))
        + 181        =UNICODE(LOWER(A11))
        + 924        =UNICODE(UPPER(A15))
        + TRUE       =PROPER(A7)=("A"&A12&"B")
        - 160        =UNICODE(CHAR(160))
        - 181        =UNICODE(CHAR(181))
        - 160        =CODE(A12)
        - 181        =CODE(A11)
        + FALSE      =ISBLANK(A12)
        + 0          =COUNTBLANK(A12)
        + 0          =N(A12)
        """;

    static readonly (string At, string Content)[] cells =
    [
        ("A1", "=UNICHAR(181)&\"g\""), ("A2", "=UNICHAR(956)&\"g\""), ("A3", "mg"), ("A4", "ng"), ("A5", "g"), ("A6", "a b"), ("A7", "=\"a\"&UNICHAR(160)&\"b\""), ("A8", "ab"),
        ("A9", "=\"5\"&UNICHAR(160)&\"mg\""), ("A10", "5 mg"), ("A11", "=UNICHAR(181)"), ("A12", "=UNICHAR(160)"), ("A13", "=\"12\"&UNICHAR(160)"), ("A14", "=\"1\"&UNICHAR(160)&\"234\""),
        ("A15", "=UNICHAR(956)"),
    ];

    static void Asked()
    {
        var b = new Book();
        foreach (var (at, content) in cells)
            if (content[0] == '=') b.F(at, content); else b.Set(at, content);
        string[] lines = Answers.Split('\n');
        for (int i = 0; i < lines.Length; i++) b.S.SetFormula(i, 2, Formula(lines[i]), FormulaKind.Dynamic);
        b.Calc();
        int forUse = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            string there = lines[i][2..lines[i].IndexOf(" =", StringComparison.Ordinal)].TrimEnd(), formula = Formula(lines[i]);
            Value here = b.S.GetValue(i, 2);
            string shown = here.IsText ? "\"" + here.Text + "\"" : here.ToString();
            bool usable = b.S.IsUsable(i, 2);
            if (usable) forUse++;
            T.True(!usable || shown == there, $"{formula}: {there} in Excel for Windows, {shown} here, for use");
            T.True(usable == (lines[i][0] == '+'), $"{formula}: {(usable ? "for use" : "for viewing only")} ({shown} here, {there} in Excel for Windows)");
        }
        T.Note($"{lines.Length} formulas that Excel for Windows answered: {forUse} for use, all as it has them.");

        static string Formula(string line) => line[(line.IndexOf(" =", StringComparison.Ordinal) + 1)..];
    }

    /// <summary>Formulas of every day over units and names: + for use, - for viewing only.</summary>
    static void Everyday()
    {
        var b = new Book();
        string[] units = ["\u00b5g/L", "mg/L", "\u00b5g/L", "ng/L", "g/L", "mg/L"];
        string[] names = ["John Smith", "John\u00a0Smith", "Mary\u00a0Jones", "Ann Lee", "Peter\u00a0Hall", "Peter\u00a0Hill"];
        for (int r = 0; r < 6; r++) { b.S.SetText(r, 0, units[r]); b.S.SetNumber(r, 1, 1 << r); b.S.SetText(r, 3, names[r]); }
        b.Set("C1", "\u03bcg/L");
        Holds(b,
        [
            // One spelling: µ is itself everywhere.
            "+ 2 =COUNTIF(A1:A6,A1)", "+ 2 =COUNTIF(A1:A6,\"mg/L\")", "+ 4 =COUNTIF(A1:A6,\"<>\"&A1)", "+ 5 =SUMIF(A1:A6,A1,B1:B6)", "+ 1 =COUNTIFS(A1:A6,A1,B1:B6,\">1\")",
            "+ 4 =ROWS(UNIQUE(A1:A6))", "+ 1 =XLOOKUP(A3,A1:A6,B1:B6)", "+ 4 =MATCH(\"ng/L\",A1:A6,0)", "+ 1 =MATCH(UNICHAR(181)&\"*\",A1:A6,0)", "+ 5 =COUNTIF(A1:A6,\"?g/L\")",
            "+ TRUE =ISNUMBER(SEARCH(UNICHAR(181),A1))", "+ FALSE =ISNUMBER(SEARCH(UNICHAR(181),A2))", "+ FALSE =A1=\"mg/L\"", "+ TRUE =A1=A3", "+ TRUE =LEFT(A1,1)=UNICHAR(181)",
            "+ 5 =SUMPRODUCT((A1:A6=A1)*B1:B6)", "+ 0.001 =IF(A1=UNICHAR(181)&\"g/L\",B1/1000,B1)", "+ 1000 =SWITCH(A1,\"mg/L\",1,UNICHAR(181)&\"g/L\",1000)", "+ TRUE =\"5 \"&A1<\"6 \"&A2",
            "+ TRUE =LEFT(A1,2)&\" a\"<LEFT(A1,2)&\" b\"", "+ 3 =ROWS(FILTER(A1:A6,(A1:A6=A1)+(A1:A6=\"ng/L\")))", "+ 0 =COUNTIF(A2:A2,C1)",
            // Its place among the letters, which decides whether the text is there too when the nearest is asked for.
            "- mg/L =INDEX(SORT(A1:A6),2)", "- 1 =COUNTIF(A1:A6,\"<mg/L\")", "- FALSE =A1<A2", "- TRUE =A1>=A2", "- 1 =XMATCH(\"zg/L\",A1:A4,1)", "- 1 =MATCH(\"kg/L\",SORT(A1:A6),1)",
            // The Greek letter beside it.
            "- TRUE =A1=C1", "- 2 =COUNTIF(A1:A6,C1)", "- 4 =COUNTIF(A1:A6,\"<>\"&C1)", "- 5 =SUMIF(A1:A6,C1,B1:B6)", "- 1 =MATCH(C1,A1:A6,0)", "- 1 =XMATCH(C1,A1:A6)", "- 1 =SEARCH(LEFT(C1,1),A1)",
            "- 2 =COUNTIF(A1:A6,LEFT(C1,1)&\"*\")", "- 4 =ROWS(UNIQUE(VSTACK(A1:A6,C1)))", "- 2 =ROWS(UNIQUE(VSTACK(A1:A6,C1),,TRUE))",
            // Names: a space that does not break is a character of its own, and a text with it still the same as itself.
            "- 2 =COUNTIF(D1:D6,D1)", "- 2 =COUNTIF(D1:D6,D2)", "+ 1 =COUNTIF(D1:D6,D3)", "+ 1 =COUNTIF(D1:D6,D4)", "- 1 =COUNTIF(D1:D6,\"Mary Jones\")", "+ 2 =COUNTIF(D1:D6,\"John*\")",
            "- 2 =COUNTIF(D1:D6,\"John S*\")", "+ 2 =COUNTIF(D1:D6,\"John?S*\")", "- 5 =ROWS(UNIQUE(D1:D6))", "+ 4 =ROWS(UNIQUE(D3:D6))", "+ 3 =MATCH(D3,D1:D6,0)", "- 1 =MATCH(D2,D1:D6,0)",
            "+ 1 =MATCH(D1,D1:D6,0)", "- 5 =SEARCH(\" \",D2)", "+ 5 =SEARCH(\" \",D1)", "+ 6 =SEARCH(\"s\",D2)", "- 4 =SEARCH(\" \",\"Ann\"&UNICHAR(160)&\"Lee Lee\")",
            "+ 4 =SEARCH(\" \",\"Ann Lee\"&UNICHAR(160)&\"Lee\")", "- 4 =SEARCH(\" L?e\",\"Ann\"&UNICHAR(160)&\"Lee Lee\")",
            // Their order: a letter decides, or a space of either kind before a letter; not one kind beside the other.
            "+ Ann Lee =INDEX(SORT(D3:D6),1)", "+ TRUE =D5<D6", "+ TRUE =D3<\"Maryann\"", "- FALSE =D1<D2", "- TRUE =D2<\"John Taylor\"",
        ]);
    }

    /// <summary>Each line: + for use or - for viewing only, the answer here, and the formula.</summary>
    static void Holds(Book b, string[] lines)
    {
        for (int i = 0; i < lines.Length; i++) b.S.SetFormula(i, 20, lines[i][(lines[i].IndexOf(" =", StringComparison.Ordinal) + 1)..], FormulaKind.Dynamic);
        b.Calc();
        for (int i = 0; i < lines.Length; i++)
        {
            string expected = lines[i][2..lines[i].IndexOf(" =", StringComparison.Ordinal)], shown = b.S.GetValue(i, 20).ToString();
            bool usable = b.S.IsUsable(i, 20);
            T.True(shown == expected && usable == (lines[i][0] == '+'), $"{lines[i][2..]}: {shown} here, {(usable ? "for use" : "for viewing only")}");
        }
    }

    /// <summary>
    /// A row in doubt counts only where every other test lets it through and the value beside it is a number. Asked of
    /// short ranges cell by cell, and again with the index that is made for long ones; there also of ranges that begin or end before
    /// the first text of the other spelling.
    /// </summary>
    static void InRows()
    {
        var b = new Book();
        string[] texts = ["\u00b5g", "\u00b5G", "mg", "\u00b5g", "\u03bcg", "a b", "a\u00a0b", "\u00b5g", "\u03bcG", "a\u00a0b"];
        for (int r = 0; r < texts.Length; r++) { b.S.SetText(r, 0, texts[r]); b.S.SetNumber(r, 1, r + 1); }
        b.Set("C1", "x").Set("C2", 2).Set("C3", 3).Set("C4", 4).Set("C5", "x").Set("C6", 6).Set("C7", 7).Set("C8", 8).Set("C9", "x").Set("C10", 10);
        string[] lines =
        [
            "- 6 =COUNTIF(A1:A10,A1)", "- 6 =COUNTIF(A1:A10,A5)", "+ 3 =COUNTIF(A1:A4,A1)", "- 3 =COUNTIF(A1:A4,A5)", "- 5 =COUNTIF(A1:A8,A1)", "+ 1 =COUNTIF(A6:A8,A1)", "- 1 =COUNTIF(A6:A8,A5)", "+ 1 =COUNTIF(A5:A6,A9)",
            "- 1 =COUNTIF(A5:A6,A1)", "- 3 =COUNTIF(A6:A10,A6)", "+ 1 =COUNTIF(A1:A6,A6)", "+ 2 =COUNTIF(A7:A10,A7)", "- 2 =COUNTIF(A7:A10,A6)", "+ 1 =COUNTIF(A1:A10,A3)",
            // The rows with the other spelling have text beside them, or another test keeps them out.
            "+ 14 =SUMIF(A1:A10,A1,C1:C10)", "- 14 =SUMIF(A1:A10,A5,C1:C10)", "- 29 =SUMIF(A1:A10,A1,B1:B10)", "+ 4 =COUNTIFS(A1:A10,A1,B1:B10,\"<9\",B1:B10,\"<>5\")", "+ 2 =COUNTIFS(B1:B10,\"<3\",A1:A10,A1)",
            "- 2 =COUNTIFS(B1:B10,\"<3\",A1:A10,A5)", "- 6 =COUNTIFS(A1:A10,A1,B1:B10,\">0\")", "+ 8 =MAXIFS(C1:C10,A1:A10,A1)", "- 9 =MAXIFS(B1:B10,A1:A10,A1)", "+ 0 =COUNTIFS(A1:A10,A1,B1:B10,\">9\")",
            // Patterns, and tests for what is not the text.
            "+ 4 =COUNTIFS(A1:A10,LEFT(A1)&\"*\",B1:B10,\"<9\",B1:B10,\"<>5\")", "- 6 =COUNTIF(A1:A10,LEFT(A1)&\"*\")", "- 4 =COUNTIF(A1:A10,\"<>\"&A1)", "+ 3 =COUNTIFS(A1:A10,\"<>\"&A1,B1:B10,\">5\",B1:B10,\"<>9\")",
            "- 3 =COUNTIFS(A1:A10,\"<>\"&LEFT(A1)&\"*\",B1:B10,\">4\")",
        ];
        Holds(b, lines);
        RangeCache.KeepAlways(true);
        try { for (int turn = 0; turn < 2; turn++) { b.Set("B1", 1 + turn).Set("B1", 1); Holds(b, lines); } }
        finally { RangeCache.KeepAlways(false); }
    }

    /// <summary>
    /// A count for every row of a long column of units: the same µ throughout, and the Greek letter after nine tenths of the
    /// rows, where the doubt is found without going through them. Beside it the same column with "ug" for the unit.
    /// </summary>
    static void Cost()
    {
        const int rows = 100_000, formulas = 20_000;
        double plain = Time("ug", "ug"), one = Time("\u00b5g", "\u00b5g"), two = Time("\u00b5g", "\u03bcg");
        T.Note($"{formulas} counts and {formulas} counts in the rows above, over {rows} rows of units: {plain:0} ms with ug, {one:0} ms with µ, {two:0} ms with µ and the Greek letter");
        T.True(one < 5 * plain + 1000 && two < 5 * plain + 1000, $"µ costs no more than five times what plain text costs ({plain:0} ms, {one:0} ms and {two:0} ms)");

        static double Time(string first, string later)
        {
            var b = new Book();
            for (int r = 0; r < rows; r++) b.S.SetText(r, 0, r % 10 == 9 ? "mg" : r < rows / 10 * 9 ? first : later);
            for (int r = 0; r < formulas; r++)
            {
                b.S.SetFormula(r, 2, $"=COUNTIF(A$1:A${rows},A{r + 1})");
                b.S.SetFormula(r, 3, $"=COUNTIF(A$1:A{r + 1 + rows - formulas},A{r + 1})");
            }
            var clock = Stopwatch.StartNew();
            b.Calc();
            double took = clock.Elapsed.TotalMilliseconds;
            b.Number("C1", rows / 10 * 9);
            b.Number("C10", rows / 10);
            T.True(b.Usable("C1") == (first == later) && b.Usable("C10") && b.Usable("D10") && b.Usable("D1"), "one spelling: for use; two: for viewing only where a range holds both");
            return took;
        }
    }
}
