#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace StatsDirect.Formulas;

internal enum XmlKind { Root, Element, Attribute, Text, Comment, Pi, Namespace }

/// <summary>A node of a document as XPath 1.0 sees it.</summary>
internal sealed class XmlNode(XmlKind kind, XmlNode? parent, string value = "")
{
    public readonly XmlKind Kind = kind;
    /// <summary>The name without its prefix, the name as written, and the namespace it is in.</summary>
    public string Name = "", QName = "", Ns = "";
    public string Value = value;
    public readonly XmlNode? Parent = parent;
    public readonly List<XmlNode> Children = [];
    public readonly List<XmlNode> Attrs = [];
    /// <summary>The prefixes an element declares, each with its namespace, in the order written ("" is the default).</summary>
    public List<KeyValuePair<string, string>> Declared = [];
    /// <summary>The node's turn in the document; a namespace node's lies just after its element's.</summary>
    public double Order;
    /// <summary>Text that was a CDATA section: kept apart from the text beside it, and never trimmed.</summary>
    public bool CData;
}

/// <summary>
/// The XML that FILTERXML reads, after the W3C's XML 1.0 and Namespaces in XML 1.0: a well-formed document without a DTD (MSXML 6, which
/// Excel reads it with, refuses one), its elements, attributes, text, comments and processing instructions as the
/// XPath 1.0 data model sees them. White space between elements is no text node (MSXML's default). Anything that is
/// not well formed is null, which FILTERXML answers with #VALUE!.
///
/// It is that reader line for line, and not .NET's own: .NET's XPath compares names by their namespaces, where
/// Excel's FILTERXML compares them as written, and the two readers differ on what they take for well formed.
///
/// White space is XML's own (a space, a tab, a line end): a no-break space alone between two tags is text, and after
/// the document's end it is an error. A comment may be empty.
/// </summary>
internal static class ExcelXml
{
    public const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

    /// <summary>XML's white space, which is XPath's too: a space, a tab, a line end.</summary>
    public static bool Space(char c) => c is ' ' or '\t' or '\n' or '\r';

    public static string Trim(string s) => s.Trim(' ', '\t', '\n', '\r');

    /// <summary>The first character of one of XML's names without the colon, and the characters after it.</summary>
    public static bool NameStart(char c) =>
        c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or '_' or (>= '\u00C0' and <= '\u00D6') or (>= '\u00D8' and <= '\u00F6') or (>= '\u00F8' and <= '\u02FF')
            or (>= '\u0370' and <= '\u037D') or (>= '\u037F' and <= '\u1FFF') or '\u200C' or '\u200D' or (>= '\u2070' and <= '\u218F') or (>= '\u2C00' and <= '\u2FEF')
            or (>= '\u3001' and <= '\uD7FF') or (>= '\uF900' and <= '\uFDCF') or (>= '\uFDF0' and <= '\uFFFD');

    public static bool NameMore(char c) => NameStart(c) || c is (>= '0' and <= '9') or '.' or '-' or '\u00B7' or (>= '\u0300' and <= '\u036F') or '\u203F' or '\u2040';

    /// <summary>A character that XML 1.0 does not allow.</summary>
    static bool Bad(char c) => c <= '\u0008' || c == '\u000B' || c == '\u000C' || (c >= '\u000E' && c <= '\u001F') || c == '\uFFFE' || c == '\uFFFF';

    const string Sp = @"[ \t\n]";
    static readonly Regex Declaration = new(
        @"^<\?xml" + Sp + "+version" + Sp + "*=" + Sp + @"*([""'])1\.[0-9]+\1(" + Sp + "+encoding" + Sp + "*=" + Sp + @"*([""'])[A-Za-z][A-Za-z0-9_.\-]*\3)?(" +
        Sp + "+standalone" + Sp + "*=" + Sp + @"*([""'])(yes|no)\5)?" + Sp + @"*\z", RegexOptions.CultureInvariant);

    static bool At(string s, int at, string text) => string.CompareOrdinal(s, at, text, 0, text.Length) == 0;

    /// <summary>Character data with its references: null for a bare &amp;, an entity other than the five, or a reference to a character XML lacks.</summary>
    static string? Text(string s)
    {
        int amp = s.IndexOf('&');
        if (amp < 0) return s;
        var t = new StringBuilder(s.Length);
        int at = 0;
        while (amp >= 0)
        {
            t.Append(s, at, amp - at);
            int end = s.IndexOf(';', amp + 1);
            if (end < 0) return null;
            var name = s.AsSpan(amp + 1, end - amp - 1);
            if (name.SequenceEqual("amp")) t.Append('&');
            else if (name.SequenceEqual("lt")) t.Append('<');
            else if (name.SequenceEqual("gt")) t.Append('>');
            else if (name.SequenceEqual("quot")) t.Append('"');
            else if (name.SequenceEqual("apos")) t.Append('\'');
            else
            {
                if (name.Length < 2 || name[0] != '#') return null;
                bool hex = name[1] == 'x';
                var digits = name[(hex ? 2 : 1)..];
                if (digits.Length == 0) return null;
                long code = 0;
                foreach (char d in digits)
                {
                    int v = hex ? (char.IsAsciiHexDigit(d) ? Convert.ToInt32(d.ToString(), 16) : -1) : char.IsAsciiDigit(d) ? d - '0' : -1;
                    if (v < 0) return null;
                    code = Math.Min(code * (hex ? 16 : 10) + v, 0x110000);
                }
                // Past the last character there is.
                if (code > 0x10FFFF) return null;
                // Half of a pair alone is let through.
                if (code < 0x10000) t.Append((char)code); else t.Append(char.ConvertFromUtf32((int)code));
            }
            at = end + 1;
            amp = s.IndexOf('&', at);
        }
        t.Append(s, at, s.Length - at);
        string text = t.ToString();
        foreach (char c in text) if (Bad(c)) return null;
        return text;
    }

    static void Declare(List<KeyValuePair<string, string>> scope, string prefix, string ns)
    {
        int at = scope.FindIndex(pair => pair.Key == prefix);
        if (at >= 0) scope[at] = new(prefix, ns); else scope.Add(new(prefix, ns));
    }

    /// <summary>A name's prefix and the rest; false for more than one colon or an empty part.</summary>
    static bool Split(string q, out string prefix, out string local)
    {
        prefix = "";
        local = q;
        int colon = q.IndexOf(':');
        if (colon < 0) return q.Length > 0;
        if (colon == 0 || colon == q.Length - 1 || q.IndexOf(':', colon + 1) >= 0) return false;
        prefix = q[..colon];
        local = q[(colon + 1)..];
        return true;
    }

    static bool Blank(string s)
    {
        foreach (char c in s) if (!Space(c)) return false;
        return true;
    }

    /// <summary>The document, or null where it is not well formed.</summary>
    public static XmlNode? Parse(string src)
    {
        string s = src.Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (char c in s) if (Bad(c)) return null;
        int p = s.Length > 0 && s[0] == '\uFEFF' ? 1 : 0;
        var root = new XmlNode(XmlKind.Root, null);
        var cur = root;
        // The prefixes in scope, the innermost element's last.
        var scopes = new List<List<KeyValuePair<string, string>>> { new() { new("xml", XmlNamespace) } };
        bool seenRoot = false;

        string? Lookup(string prefix)
        {
            for (int i = scopes.Count - 1; i >= 0; i--)
                foreach (var pair in scopes[i])
                    if (pair.Key == prefix) return pair.Value;
            return null;
        }
        string? Name()
        {
            if (p >= s.Length || !(s[p] == ':' || NameStart(s[p]))) return null;
            int start = p++;
            while (p < s.Length && (s[p] == ':' || NameMore(s[p]))) p++;
            return s[start..p];
        }
        void Ws() { while (p < s.Length && s[p] is ' ' or '\t' or '\n') p++; }
        // Character data joins the text before it; a CDATA section is a text node of its own, as MSXML keeps it.
        void PushText(string t, bool cdata)
        {
            var last = cur.Children.Count > 0 ? cur.Children[^1] : null;
            if (!cdata && last is { Kind: XmlKind.Text, CData: false }) last.Value += t;
            else cur.Children.Add(new XmlNode(XmlKind.Text, cur, t) { CData = cdata });
        }

        if (At(s, p, "<?xml") && p + 5 < s.Length && (Space(s[p + 5]) || s[p + 5] == '?'))
        {
            int end = s.IndexOf("?>", p, StringComparison.Ordinal);
            if (end < 0 || !Declaration.IsMatch(s[p..end])) return null;
            p = end + 2;
        }
        while (p < s.Length)
        {
            int lt = s.IndexOf('<', p);
            string chunk = s[p..(lt < 0 ? s.Length : lt)];
            if (chunk.Length > 0)
            {
                if (cur == root)
                {
                    if (!Blank(chunk)) return null;
                }
                else
                {
                    if (chunk.Contains("]]>", StringComparison.Ordinal)) return null;
                    string? t = Text(chunk);
                    if (t == null) return null;
                    PushText(t, false);
                }
            }
            if (lt < 0) break;
            p = lt;
            if (At(s, p, "<!--"))
            {
                int end = s.IndexOf("-->", p + 4, StringComparison.Ordinal);
                // No two hyphens together inside, and none at the end.
                if (end < 0 || s.AsSpan(p + 4, end - p - 4).Contains("--", StringComparison.Ordinal) || (end > p + 4 && s[end - 1] == '-')) return null;
                cur.Children.Add(new XmlNode(XmlKind.Comment, cur, s[(p + 4)..end]));
                p = end + 3;
            }
            else if (At(s, p, "<![CDATA["))
            {
                int end = s.IndexOf("]]>", p + 9, StringComparison.Ordinal);
                if (end < 0 || cur == root) return null;
                PushText(s[(p + 9)..end], true);
                p = end + 3;
            }
            else if (At(s, p, "<?"))
            {
                p += 2;
                string? target = Name();
                int end = s.IndexOf("?>", p, StringComparison.Ordinal);
                if (target == null || end < 0 || target.Equals("xml", StringComparison.OrdinalIgnoreCase) || target.Contains(':') || (p < end && !(s[p] is ' ' or '\t' or '\n'))) return null;
                cur.Children.Add(new XmlNode(XmlKind.Pi, cur, s[p..end].TrimStart(' ', '\t', '\n')) { Name = target, QName = target });
                p = end + 2;
            }
            else if (At(s, p, "</"))
            {
                p += 2;
                string? q = Name();
                Ws();
                if (q == null || q != cur.QName || p >= s.Length || s[p] != '>') return null;
                p++;
                scopes.RemoveAt(scopes.Count - 1);
                cur = cur.Parent!;
            }
            else if (p + 1 < s.Length && s[p + 1] == '!') return null;
            else
            {
                p++;
                string? q = Name();
                if (q == null || (cur == root && seenRoot)) return null;
                var el = new XmlNode(XmlKind.Element, cur) { QName = q };
                var raw = new List<KeyValuePair<string, string>>();
                var scope = new List<KeyValuePair<string, string>>();
                for (;;)
                {
                    int before = p;
                    Ws();
                    if ((p < s.Length && s[p] == '>') || At(s, p, "/>")) break;
                    if (p == before) return null;
                    string? a = Name();
                    Ws();
                    if (a == null || p >= s.Length || s[p] != '=') return null;
                    p++;
                    Ws();
                    if (p >= s.Length || (s[p] != '"' && s[p] != '\'')) return null;
                    int end = s.IndexOf(s[p], p + 1);
                    if (end < 0) return null;
                    string v = s[(p + 1)..end];
                    p = end + 1;
                    if (v.Contains('<') || raw.Exists(pair => pair.Key == a)) return null;
                    string? t = Text(v.Replace('\t', ' ').Replace('\n', ' '));
                    if (t == null) return null;
                    if (a == "xmlns") Declare(scope, "", t);
                    else if (a.StartsWith("xmlns:", StringComparison.Ordinal))
                    {
                        if (t.Length == 0 || a == "xmlns:xmlns") return null;
                        Declare(scope, a[6..], t);
                    }
                    else raw.Add(new(a, t));
                }
                scopes.Add(scope);
                el.Declared = scope;
                if (!Split(q, out string prefix, out string local)) return null;
                string? ns = Lookup(prefix) ?? (prefix.Length > 0 ? null : "");
                if (ns == null) return null;
                el.Name = local;
                el.Ns = ns;
                foreach (var (a, v) in raw)
                {
                    if (!Split(a, out string aPrefix, out string aLocal)) return null;
                    // an attribute without a prefix is in no namespace, whatever the default
                    string? aNs = aPrefix.Length > 0 ? Lookup(aPrefix) : "";
                    if (aNs == null) return null;
                    if (el.Attrs.Exists(x => x.Name == aLocal && x.Ns == aNs)) return null;
                    el.Attrs.Add(new XmlNode(XmlKind.Attribute, el, v) { Name = aLocal, QName = a, Ns = aNs });
                }
                cur.Children.Add(el);
                if (cur == root) seenRoot = true;
                if (At(s, p, "/>"))
                {
                    p += 2;
                    scopes.RemoveAt(scopes.Count - 1);
                }
                else
                {
                    p++;
                    cur = el;
                }
            }
        }
        if (cur != root || !seenRoot) return null;

        // Each node's turn in the document: itself, its attributes, then what it holds. Text of white space alone,
        // outside a CDATA section, is no node.
        double order = 0;
        var stack = new Stack<XmlNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            n.Order = order++;
            foreach (var a in n.Attrs) a.Order = order++;
            n.Children.RemoveAll(c => c.Kind == XmlKind.Text && !c.CData && Blank(c.Value));
            for (int i = n.Children.Count - 1; i >= 0; i--) stack.Push(n.Children[i]);
        }
        return root;
    }

    /// <summary>The string-value of a node: the text of everything inside an element or the document, a leaf's own text.</summary>
    public static string StringValue(XmlNode n)
    {
        if (n.Kind != XmlKind.Element && n.Kind != XmlKind.Root) return n.Value;
        var text = new StringBuilder();
        var stack = new Stack<XmlNode>();
        for (int i = n.Children.Count - 1; i >= 0; i--) stack.Push(n.Children[i]);
        while (stack.Count > 0)
        {
            var c = stack.Pop();
            if (c.Kind == XmlKind.Text) text.Append(c.Value);
            else if (c.Kind == XmlKind.Element)
                for (int i = c.Children.Count - 1; i >= 0; i--) stack.Push(c.Children[i]);
        }
        return text.ToString();
    }
}
