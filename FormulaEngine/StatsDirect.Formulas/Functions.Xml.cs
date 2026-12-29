#nullable enable
using System;

namespace StatsDirect.Formulas;

/// <summary>
/// FILTERXML: the nodes that an XPath expression
/// selects in XML text (ExcelXml, ExcelXPath), each node's own text as a number, a logical value or text; one node
/// gives a value and several a column. XML that is not well formed, an expression that is not XPath or gives no
/// nodes, and a node without text are #VALUE!, as in Excel for Windows. It is not on the checked list: its results
/// are for viewing only until Excel has been seen.
/// </summary>
static partial class FunctionTable
{
    static void RegisterXml()
    {
        // Given several texts it answers for each, a column of nodes by its first.
        Reg("FILTERXML", 2, 2, Patterned(EachOf((v, _) =>
        {
            if (!ToText(v[0], out string xml, out var e) || !ToText(v[1], out string xpath, out e)) return e;
            var doc = ExcelXml.Parse(xml);
            if (doc == null) return VALUE;
            var nodes = ExcelXPath.Select(doc, xpath, out string? declined);
            if (declined != null)
            {
                // (Patterned puts the reason on the workbook's list.)
                ExcelPattern.Refused = declined;
                return NotCalculatedHere;
            }
            if (nodes == null || nodes.Count == 0) return VALUE;
            if (nodes.Count == 1) return NodeValue(nodes[0]);
            var column = new ArrayValue(nodes.Count, 1);
            for (int k = 0; k < nodes.Count; k++) column.Set(k, NodeValue(nodes[k]));
            column.DetectNumbers();
            return Value.Arr(column);
        }, firstOfMany: true)));
    }

    /// <summary>
    /// A node's own text as Excel takes it: an element's pieces of text joined, each trimmed unless it was a CDATA
    /// section; an attribute's value trimmed. Null for an element without text and for a node that holds none (text
    /// itself, a comment, a processing instruction, the document).
    /// </summary>
    static string? OwnText(XmlNode n)
    {
        static string Trim(string s) => s.Trim(' ', '\t', '\n', '\r');
        if (n.Kind is XmlKind.Text or XmlKind.Comment or XmlKind.Pi or XmlKind.Root) return null;
        if (n.Kind != XmlKind.Element) return Trim(n.Value);
        var text = new System.Text.StringBuilder();
        foreach (var c in n.Children)
            if (c.Kind == XmlKind.Text) text.Append(c.CData ? c.Value : Trim(c.Value));
        return text.Length == 0 ? null : text.ToString();
    }

    /// <summary>
    /// A node's value: the number or the logical value that its text reads as, else the text; #VALUE! for a node
    /// without text. Text that is no plain number may still be a number, a date or a time by a region's rules ("1,5",
    /// "2024-05-17", "$5", "3 May"): as everywhere in this engine it is not guessed at, and the formula is not
    /// calculated. RegionText says which text that is, as it does for COUNTIF: "b12" and "0x10" are text everywhere.
    /// </summary>
    static Value NodeValue(XmlNode n)
    {
        string? s = OwnText(n);
        if (s == null) return VALUE;
        if (Value.TryParseNumber(s, out double x)) return Value.Num(x);
        if (s.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) return Value.Bool(true);
        if (s.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return Value.Bool(false);
        // NotANumber counts the doubt; a number out of Excel's reach (1E-400) is in no doubt, and stays text.
        if (RegionText.Read(s) != null && Value.NotANumber(Value.Str(s)) is { Error: ErrorCode.Unsupported } doubt) return doubt;
        return s.Length > 32767 ? VALUE : Value.Str(s);
    }
}
