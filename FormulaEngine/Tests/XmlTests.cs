using System.Globalization;
using System.Text;
using System.Text.Json;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// FILTERXML: the reader of XML (ExcelXml), XPath (ExcelXPath) and the function.
///
/// reference-xml.txt holds recorded answers for 3,000 made-up documents, some spoilt on purpose, each with one or two
/// made-up expressions: whether the XML is well formed, whether the expression is one, and what it comes to, be it
/// nodes, text, a number or a logical value. The first test holds the engine to all of it, but for the cases that come
/// to one of the places where the recorded answers depart from the recommendations and the engine does not (an empty
/// comment, the siblings of a namespace node, a logical value on the left of &lt; or &gt;): those are left out there
/// and worked by hand in the second test. Nothing here has been compared with Excel itself, where FILTERXML exists on
/// Windows alone: the function is for viewing only.
/// </summary>
static class XmlTests
{
    public static void All()
    {
        T.Run("XML and XPath, beside recorded answers", Beside);
        T.Run("FILTERXML in formulas", InFormulas);
        T.RunLong("FILTERXML: what is not calculated", NotCalculated);
    }

    static string Shown(string s)
    {
        var text = new StringBuilder();
        foreach (char c in s)
            if (c is < ' ' or > '~') text.Append(@"\u").Append(((int)c).ToString("x4")); else text.Append(c);
        return text.Length > 160 ? text.ToString(0, 160) + "..." : text.ToString();
    }

    static string KindName(XmlKind kind) => kind switch
    {
        XmlKind.Root => "root", XmlKind.Element => "element", XmlKind.Attribute => "attribute", XmlKind.Text => "text", XmlKind.Comment => "comment", XmlKind.Pi => "pi", _ => "namespace",
    };

    /// <summary>A number as the file writes it.</summary>
    static double Number(string s) => s switch
    {
        "NaN" => double.NaN, "Infinity" => double.PositiveInfinity, "-Infinity" => double.NegativeInfinity,
        _ => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture),
    };

    static void Beside()
    {
        int malformed = 0, none = 0, nodes = 0, texts = 0, numbers = 0, logical = 0, declinedHere = 0, departures = 0;
        var wrong = new List<string>();
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "reference-xml.txt")))
        {
            using var json = JsonDocument.Parse(line);
            var row = json.RootElement;
            string xml = row[0].GetString()!, xpath = row[1].GetString()!;
            var there = row[2];
            if (xml.Contains("<!---->")) { departures++; continue; }
            var doc = ExcelXml.Parse(xml);
            if ((doc == null) != (there.ValueKind == JsonValueKind.Null))
            {
                wrong.Add($"well formed {(doc == null ? "there and not here" : "here and not there")}: {Shown(xml)}");
                continue;
            }
            if (doc == null) { malformed++; continue; }
            int before = ExcelXPath.Departures;
            object? here = ExcelXPath.Evaluate(doc, xpath, out string? declined);
            if (declined != null) { declinedHere++; continue; }
            if (ExcelXPath.Departures != before) { departures++; continue; }
            bool same;
            string shown;
            if (there.TryGetProperty("x", out _))
            {
                none++;
                same = here == null;
                shown = "no expression, or one that fails";
            }
            else if (there.TryGetProperty("n", out var list))
            {
                nodes++;
                shown = string.Join(",", list.EnumerateArray().Select(x => x.GetString()));
                same = here is List<XmlNode> ns && string.Join(",", ns.Select(n => $"{n.Order.ToString("R", CultureInfo.InvariantCulture)}:{KindName(n.Kind)}:{n.QName}")) == shown;
                shown = "nodes " + shown;
            }
            else if (there.TryGetProperty("s", out var text))
            {
                texts++;
                same = here is string s && s == text.GetString();
                shown = "the text \"" + Shown(text.GetString()!) + "\"";
            }
            else if (there.TryGetProperty("b", out var flag))
            {
                logical++;
                same = here is bool b && b == flag.GetBoolean();
                shown = flag.GetBoolean() ? "true" : "false";
            }
            else
            {
                numbers++;
                double want = Number(there.GetProperty("d").GetString()!);
                same = here is double d && (double.IsNaN(want) ? double.IsNaN(d) : BitConverter.DoubleToInt64Bits(d) == BitConverter.DoubleToInt64Bits(want));
                shown = "the number " + there.GetProperty("d").GetString();
            }
            if (same) continue;
            string got = here switch
            {
                null => "no expression, or one that fails",
                List<XmlNode> ns => "nodes " + string.Join(",", ns.Select(n => $"{n.Order.ToString("R", CultureInfo.InvariantCulture)}:{KindName(n.Kind)}:{n.QName}")),
                string s => "the text \"" + Shown(s) + "\"",
                bool b => b ? "true" : "false",
                double d => "the number " + d.ToString("R", CultureInfo.InvariantCulture),
                _ => "?",
            };
            wrong.Add($"{Shown(xpath)} in {Shown(xml)}: there {shown}, here {got}");
        }
        T.Note($"{malformed} documents that are not well formed, to both; of the expressions in the others {nodes} give the same nodes, {texts} the same text, {numbers} the same number, " +
               $"{logical} the same logical value, and {none} are no expression to both; {declinedHere} not worked out here; " +
               $"{departures} left out, where the recorded answers depart from the recommendations.");
        if (Environment.GetEnvironmentVariable("XML_DIFFERENCES") is { Length: > 0 } file) File.WriteAllLines(file, wrong);
        T.True(wrong.Count == 0, $"{wrong.Count} differ: " + string.Join("; ", wrong.Take(6)));
        T.True(malformed > 500 && nodes > 1500 && texts > 200 && numbers > 200 && logical > 400 && none > 200, "the reference holds enough of each kind");
        T.True(declinedHere <= 5, "hardly any made-up expression is left alone");
        T.True(departures <= 150, $"few are left out ({departures})");
    }

    const string Orders =
        "<orders xmlns:x='urn:x'><order id='7' paid='true'><item>pen</item><qty>3</qty><price>1.5</price></order>" +
        "<order id='8'><item>ink</item><qty>10</qty><price>4</price></order><x:note>late</x:note></orders>";

    static void InFormulas()
    {
        var b = new Book();
        b.Set("A1", Orders);
        (string At, string Formula, object Expected, string What)[] cases =
        [
            ("C1", "=FILTERXML(A1,\"//order[1]/item\")", "pen", "the text of one node"),
            ("C2", "=FILTERXML(A1,\"//order[2]/qty\")", 10.0, "text that is a number is a number"),
            ("C3", "=FILTERXML(A1,\"//order[@id='8']/price\")", 4.0, "a test of an attribute"),
            ("C4", "=FILTERXML(A1,\"//order/@paid\")", true, "text that is a logical value is one"),
            ("C5", "=FILTERXML(A1,\"//x:note\")", "late", "a name with its prefix, as written"),
            ("C6", "=FILTERXML(A1,\"count(//order)\")", ErrorCode.Value, "a number is no node"),
            ("C7", "=FILTERXML(A1,\"//nothing\")", ErrorCode.Value, "no node found"),
            ("C8", "=FILTERXML(\"<a><b></a>\",\"//b\")", ErrorCode.Value, "XML that is not well formed"),
            ("C9", "=FILTERXML(A1,\"//order[\")", ErrorCode.Value, "an expression that is none"),
            ("C10", "=FILTERXML(A1,\"//order[qty>5]/item\")", "ink", "a test of a number inside"),
            ("C11", "=FILTERXML(A1,\"//order[last()]/@id\")", 8.0, "the last of its kind"),
            ("C12", "=SUM(FILTERXML(A1,\"//qty\"))", 13.0, "a column of numbers, added up"),
            ("C13", "=FILTERXML(\"<a> 1.50 </a>\",\"/a\")", 1.5, "white space round a number"),
            ("C14", "=FILTERXML(\"<a><![CDATA[ x ]]></a>\",\"/a\")", " x ", "a CDATA section is not trimmed"),
            ("C15", "=FILTERXML(\"<a>one<b>two</b>three</a>\",\"/a\")", "onethree", "an element's own text, without what its elements hold"),
            ("C16", "=FILTERXML(\"<a>1E-400</a>\",\"/a\")", "1E-400", "a number too small to hold stays text"),
            ("C17", "=FILTERXML(\"<a><b/></a>\",\"//b\")", ErrorCode.Value, "an element without text"),
            ("C18", "=FILTERXML(\"<a k=''/>\",\"//@k\")", "", "an attribute that is empty is empty text"),
            ("C19", "=FILTERXML(\"<a xmlns='urn:d'><b>5</b></a>\",\"//b\")", 5.0, "a name under a default namespace is found as written"),
            ("C20", "=FILTERXML(\"<a>&lt;b&gt; &amp; &#65;</a>\",\"/a\")", "<b> & A", "references to characters"),
            ("C21", "=FILTERXML(A1,\"//order[item='ink']/@id\")", 8.0, "a test of text inside"),
            ("C22", "=FILTERXML(A1,\"//item[contains(.,'n')][2]\")", ErrorCode.Value, "a second test on what the first left: no second"),
            ("C23", "=FILTERXML(A1,\"(//item[contains(.,'n')])[2]\")", "ink", "the second of all that pass a test"),
            ("C24", "=FILTERXML(A1,\"//order[sum(qty) * sum(price) = 40]/item\")", "ink", "arithmetic inside a test"),
            ("C25", "=FILTERXML(A1,\"//*[starts-with(name(),'x:')]\")", "late", "a function of a name"),
            ("C26", "=FILTERXML(A1,\"//qty[. = //price * 2]\")", 3.0, "a comparison of nodes with a number"),
            ("C27", "=FILTERXML(A1,\"//order[1]/following-sibling::order/item\")", "ink", "an axis"),
            ("C28", "=ROWS(FILTERXML(REPT(\"<a>\",4000)&\"x\"&REPT(\"</a>\",4000),\"//a\"))", 4000.0, "a document 4,000 elements deep"),
            ("C29", "=FILTERXML(REPT(\"<a>\",4000)&\"x\"&REPT(\"</a>\",4000),\"//a[not(a)]\")", "x", "and the innermost of them"),
            ("C41", "=FILTERXML(\"<a id='b12'/>\",\"//@id\")", "b12", "a letter and digits are text in every region"),
            ("C42", "=FILTERXML(\"<a>0x10</a>\",\"/a\")", "0x10", "and so is this"),
            // By the recommendations, where the recorded answers have it otherwise.
            ("C30", "=FILTERXML(\"<a><!----><b>1</b></a>\",\"//b\")", 1.0, "a comment may be empty"),
            ("C31", "=FILTERXML(\"<a>\"&UNICHAR(160)&\"</a>\",\"/a\")", "\u00a0", "a no-break space is text, not white space"),
            ("C32", "=FILTERXML(\"<a>1</a>\"&UNICHAR(160),\"/a\")", ErrorCode.Value, "and after the document's end it is an error"),
            ("C33", "=FILTERXML(\"<a>1</a>\",\"/a\"&UNICHAR(160))", ErrorCode.Value, "and so it is in an expression"),
            ("C34", "=FILTERXML(\"<a><b>12</b></a>\",\"//b[number('\"&UNICHAR(160)&\"12')=12]\")", ErrorCode.Value, "and round a number in text"),
            ("C35", "=FILTERXML(\"<r xmlns:x='urn:x'><x:t id='q'>s<b/>f</x:t></r>\",\"//x:t[count(namespace::x/following-sibling::node())=0]/@id\")", "q", "a namespace node has no siblings after it"),
            ("C36", "=FILTERXML(\"<r xmlns:x='urn:x'><x:t id='q'>s<b/>f</x:t></r>\",\"//x:t[count(namespace::x/preceding-sibling::node())=0]/@id\")", "q", "and none before it"),
            ("C37", "=FILTERXML(\"<a><b>1</b></a>\",\"//b[true() > //nothing]\")", 1.0, "true is more than no nodes"),
            ("C38", "=FILTERXML(\"<a><b>1</b></a>\",\"//b[false() < //b]\")", 1.0, "false is less than some nodes"),
            ("C39", "=FILTERXML(\"<a><b>1</b></a>\",\"//b[//nothing < true()]\")", 1.0, "and no nodes are less than true"),
            ("C40", "=FILTERXML(\"<a><b>1</b></a>\",\"//b[true() < //nothing]\")", ErrorCode.Value, "true is not less than no nodes"),
        ];
        foreach (var (at, formula, _, _) in cases) b.F(at, formula);
        b.F("E1", "=FILTERXML(A1,\"//item\")");
        b.F("F1", "=FILTERXML(A1,\"//order\")");
        b.F("G1", "=FILTERXML(A1,\"//order/@id | //price\")");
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
        b.Text("E1", "pen", "several nodes fill a column");
        b.Text("E2", "ink", "several nodes fill a column");
        b.Error("F1", ErrorCode.Value, "each element without text of its own");
        b.Error("F2", ErrorCode.Value, "each element without text of its own");
        double[] mixed = [7, 1.5, 8, 4];
        for (int i = 0; i < 4; i++) b.Number("G" + (i + 1), mixed[i], "nodes of two paths, in the document's order");
        T.Same(b.W.NotCalculated.Count, 0, "all of it is calculated");
    }

    static void NotCalculated()
    {
        // Text that may be a number, a date or a time by a region's rules is never guessed at ("Room" might be the
        // name of a month, for all this engine knows).
        var b = new Book();
        b.F("C1", "=FILTERXML(\"<a>Room 12</a>\",\"/a\")").F("C2", "=FILTERXML(\"<a>2024-05-17</a>\",\"/a\")").F("C3", "=FILTERXML(\"<a>1,5</a>\",\"/a\")");
        b.F("C4", "=FILTERXML(\"<a>$5</a>\",\"/a\")").F("C5", "=FILTERXML(\"<a>12:30</a>\",\"/a\")").F("C6", "=FILTERXML(\"<r><a>x</a><a>3 May</a></r>\",\"//a\")");
        b.F("C8", "=FILTERXML(\"<a>\"&UNICHAR(160)&\"7</a>\",\"/a\")");
        b.Calc();
        foreach (string at in (string[])["C1", "C2", "C3", "C4", "C5", "C6", "C8"])
        {
            b.Error(at, ErrorCode.Unsupported, "text that a region's rules may make a number");
            T.True(!b.Usable(at), "and nothing usable comes of it");
        }

        // An expression that would take minutes is given up.
        b = new Book();
        b.F("C1", "=FILTERXML(\"<r>\"&REPT(\"<a/>\",3000)&\"</r>\",\"//a[count(//a[count(//a)>0])>0]\")");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        b.Calc();
        clock.Stop();
        b.Error("C1", ErrorCode.Unsupported, "an expression that takes too long");
        T.True(b.W.NotCalculated.Contains(ExcelXPath.TooSlow), "the workbook says why: " + string.Join("; ", b.W.NotCalculated));
        T.True(clock.Elapsed.TotalSeconds < 10 * T.Slower, $"given up in good time ({clock.Elapsed.TotalSeconds:0.0} s)");

        // One nested too deeply for the room there is, on a thread with little: left alone, and the program goes on.
        var doc = ExcelXml.Parse("<a>1</a>")!;
        string deep = new string('(', 10000) + "/a" + new string(')', 10000), minus = new string('-', 20000) + "1";
        string? first = null, second = null;
        object? value = null;
        var thread = new Thread(() =>
        {
            ExcelXPath.Evaluate(doc, deep, out first);
            ExcelXPath.Evaluate(doc, minus, out second);
            value = ExcelXPath.Evaluate(doc, "((((/a))))", out _);
        }, 256 * 1024);
        thread.Start();
        thread.Join();
        T.Same(first, ExcelXPath.TooDeep, "ten thousand brackets, one inside another");
        T.Same(second, ExcelXPath.TooDeep, "twenty thousand minus signs");
        T.True(value is List<XmlNode> { Count: 1 }, "and four brackets after them are worked out");

        // A number below a millionth that needs more than twenty decimal places is not written out.
        T.Same(ExcelXPath.Evaluate(doc, "string(1 div 3000000)", out string? why), null, "such a number as text");
        T.Same(why, ExcelXPath.LongNumber, "and the reason");
        T.Same(ExcelXPath.Evaluate(doc, "string(1 div 8000000)", out _), "0.000000125", "a number below a millionth that needs few");
        T.Same(ExcelXPath.Evaluate(doc, "string(1000000000000 * 1000000000000)", out _), "1000000000000000000000000", "a large number in full");
        T.Same(ExcelXPath.Evaluate(doc, "string(1 div 3)", out _), "0.3333333333333333", "the shortest digits that give the number back");
        T.Same(ExcelXPath.Evaluate(doc, "string(-0.000001)", out _), "-0.000001", "a millionth");
    }
}
