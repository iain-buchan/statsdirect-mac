#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

namespace StatsDirect.Formulas;

/// <summary>
/// XPath 1.0 over the nodes of ExcelXml, after the W3C's recommendation: the axes, node tests, predicates, operators and the core functions. A name
/// test compares the name as written, prefix and all, whatever namespace it is in, as Excel's FILTERXML does (//b
/// finds b under a default namespace, //x:a finds x:a). There are no variables; an expression outside the grammar is
/// no expression.
///
/// A value is a number (double), text (string), a logical value (bool) or nodes (a list of XmlNode).
///
/// Three things are not calculated: an expression that would take very long, one nested so deeply that working it out
/// would run out of room, and a number below a millionth that needs more than twenty decimal places to write out.
///
/// Three points where readers of XPath often part from the recommendation, and this one keeps to it. White space is
/// XML's (a space, a tab, a line end) between the parts of an expression, round a number in text and in
/// normalize-space. A namespace node has no siblings. And a logical value compared with nodes by &lt; or &gt; keeps its
/// side.
/// </summary>
internal static class ExcelXPath
{
    public const string TooSlow = "an XPath expression that takes too long";
    public const string TooDeep = "an XPath expression nested too deeply";
    public const string LongNumber = "an XPath number that takes more than twenty decimal places to write out";

    sealed class Fail : Exception;
    sealed class Declined(string why) : Exception(why);

    readonly record struct Ctx(XmlNode Node, int Pos, int Size);
    delegate object Eval(Ctx c);
    delegate List<XmlNode> Step(XmlNode n);

    /// <summary>Visits of nodes left to this thread's search.</summary>
    [ThreadStatic] static long budget;

    /// <summary>
    /// How often, on this thread, an expression came to one of the two places in working it out where the recorded
    /// answers of the tests (reference-xml.txt) depart from XPath 1.0: the siblings of a namespace node, and a logical
    /// value on the left of &lt; or &gt; with nodes on the right. The tests leave such expressions out.
    /// </summary>
    [ThreadStatic] internal static int Departures;

    static void Spend(int visits)
    {
        long before = budget;
        if ((budget -= visits) < 0) throw new Declined(TooSlow);
        if (before >> 12 != budget >> 12) EvalContext.Look();
    }

    static void Deep()
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) throw new Declined(TooDeep);
    }

    /// <summary>
    /// The nodes an expression selects from the document: null for an expression that is not one or gives no nodes
    /// as its value, and null with <paramref name="declined"/> where it was not worked out.
    /// </summary>
    public static List<XmlNode>? Select(XmlNode doc, string src, out string? declined) => Evaluate(doc, src, out declined) as List<XmlNode>;

    /// <summary>What an expression comes to from the document: nodes, text, a number or a logical value; null as for Select.</summary>
    public static object? Evaluate(XmlNode doc, string src, out string? declined)
    {
        declined = null;
        budget = 100_000_000;
        try
        {
            return new Parser(Tokens(src)).Compile()(new Ctx(doc, 1, 1));
        }
        catch (Fail) { return null; }
        catch (Declined why) { declined = why.Message; return null; }
    }

    // Tokens: numbers, literals, names (with a prefix or *), two-character operators, single characters.
    static List<string> Tokens(string src)
    {
        var tokens = new List<string>();
        int i = 0;
        while (i < src.Length)
        {
            while (i < src.Length && ExcelXml.Space(src[i])) i++;
            if (i >= src.Length) break;
            int start = i;
            char c = src[i];
            bool Digits() { int from = i; while (i < src.Length && char.IsAsciiDigit(src[i])) i++; return i > from; }
            void Name() { i++; while (i < src.Length && ExcelXml.NameMore(src[i])) i++; }
            if (char.IsAsciiDigit(c))
            {
                Digits();
                if (i < src.Length && src[i] == '.') { i++; Digits(); }
            }
            else if (c == '.' && i + 1 < src.Length && char.IsAsciiDigit(src[i + 1])) { i++; Digits(); }
            else if (c is '"' or '\'')
            {
                int end = src.IndexOf(c, i + 1);
                if (end < 0) throw new Fail();
                i = end + 1;
            }
            else if (ExcelXml.NameStart(c))
            {
                Name();
                if (i + 1 < src.Length && src[i] == ':')
                {
                    if (src[i + 1] == '*') i += 2;
                    else if (ExcelXml.NameStart(src[i + 1])) { i++; Name(); }
                }
            }
            else if (i + 1 < src.Length && src.AsSpan(i, 2) is "//" or "::" or ".." or "!=" or "<=" or ">=") i += 2;
            else if ("$/()[]@,|+-=<>*.".Contains(c)) i++;
            else throw new Fail();
            tokens.Add(src[start..i]);
        }
        return tokens;
    }

    static bool IsName(string? s) => s is { Length: > 0 } && ExcelXml.NameStart(s[0]);

    static string StringValue(XmlNode n)
    {
        Spend(1 + n.Children.Count);
        return ExcelXml.StringValue(n);
    }

    /// <summary>XPath's number of a text: digits with one point, signed, between white space; anything else is no number.</summary>
    static double NumberOf(string text)
    {
        string s = ExcelXml.Trim(text);
        int k = s.StartsWith('-') ? 1 : 0, whole = 0, fraction = 0;
        while (k < s.Length && char.IsAsciiDigit(s[k])) { k++; whole++; }
        if (k < s.Length && s[k] == '.')
        {
            k++;
            while (k < s.Length && char.IsAsciiDigit(s[k])) { k++; fraction++; }
        }
        if (k < s.Length || whole + fraction == 0) return double.NaN;
        return double.Parse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }

    static double ToNumber(object v) => v switch
    {
        double d => d,
        bool b => b ? 1 : 0,
        List<XmlNode> ns => NumberOf(ns.Count > 0 ? StringValue(ns[0]) : ""),
        _ => NumberOf((string)v),
    };

    /// <summary>
    /// XPath's text of a number: no exponent, whole numbers without a point; the shortest digits that give the number
    /// back.
    /// </summary>
    static string NumberText(double n)
    {
        if (double.IsNaN(n)) return "NaN";
        if (double.IsInfinity(n)) return n > 0 ? "Infinity" : "-Infinity";
        if (n == 0) return "0";
        string r = Math.Abs(n).ToString("R", CultureInfo.InvariantCulture);
        int e = r.IndexOf('E');
        string mantissa = e < 0 ? r : r[..e];
        int point = mantissa.IndexOf('.');
        string digits = point < 0 ? mantissa : mantissa.Remove(point, 1);
        // Where the point stands among the digits.
        int place = (point < 0 ? mantissa.Length : point) + (e < 0 ? 0 : int.Parse(r.AsSpan(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
        int zeros = 0;
        while (zeros < digits.Length - 1 && digits[zeros] == '0') zeros++;
        digits = digits[zeros..];
        place -= zeros;
        var text = new StringBuilder(n < 0 ? "-" : "");
        if (place <= 0)
        {
            if (place <= -6 && digits.Length - place > 20) throw new Declined(LongNumber);
            text.Append("0.").Append('0', -place).Append(digits);
        }
        else if (place >= digits.Length) text.Append(digits).Append('0', place - digits.Length);
        else text.Append(digits, 0, place).Append('.').Append(digits, place, digits.Length - place);
        return text.ToString();
    }

    static string ToStr(object v) => v switch
    {
        List<XmlNode> ns => ns.Count > 0 ? StringValue(ns[0]) : "",
        double d => NumberText(d),
        bool b => b ? "true" : "false",
        _ => (string)v,
    };

    static bool ToBoolean(object v) => v switch
    {
        List<XmlNode> ns => ns.Count > 0,
        double d => d != 0 && !double.IsNaN(d),
        string s => s.Length > 0,
        _ => (bool)v,
    };

    /// <summary>Nodes in the document's order, each once.</summary>
    static List<XmlNode> Ordered(IEnumerable<XmlNode> ns)
    {
        var ordered = ns.Distinct().OrderBy(n => n.Order).ToList();
        Spend(ordered.Count);
        return ordered;
    }

    static void Descendants(XmlNode n, List<XmlNode> into)
    {
        var stack = new Stack<XmlNode>();
        for (int k = n.Children.Count - 1; k >= 0; k--) stack.Push(n.Children[k]);
        while (stack.Count > 0)
        {
            var c = stack.Pop();
            into.Add(c);
            for (int k = c.Children.Count - 1; k >= 0; k--) stack.Push(c.Children[k]);
        }
    }

    /// <summary>How many nodes and attributes lie inside a node, so that the nodes following it start past them.</summary>
    static int CountBelow(XmlNode n)
    {
        var inside = new List<XmlNode>();
        Descendants(n, inside);
        int count = n.Attrs.Count;
        foreach (var c in inside) count += 1 + c.Attrs.Count;
        return count;
    }

    /// <summary>The nodes along an axis from a node, in the axis's own order (the nearest first on an axis that runs backwards).</summary>
    static List<XmlNode> Axis(string name, XmlNode n)
    {
        var nodes = AxisOf(name, n);
        Spend(1 + nodes.Count);
        return nodes;
    }

    static List<XmlNode> AxisOf(string name, XmlNode n)
    {
        var o = new List<XmlNode>();
        switch (name)
        {
            case "child": return n.Children;
            case "attribute": return n.Attrs;
            case "self": o.Add(n); return o;
            case "parent":
                if (n.Parent != null) o.Add(n.Parent);
                return o;
            case "descendant": Descendants(n, o); return o;
            case "descendant-or-self": o.Add(n); Descendants(n, o); return o;
            case "ancestor":
            case "ancestor-or-self":
                for (var p = name == "ancestor" ? n.Parent : n; p != null; p = p.Parent) o.Add(p);
                return o;
            case "following-sibling":
            case "preceding-sibling":
            {
                // An attribute has no siblings, and neither has a namespace node.
                if (n.Kind == XmlKind.Namespace) Departures++;
                if (n.Parent == null || n.Kind is XmlKind.Attribute or XmlKind.Namespace) return o;
                var siblings = n.Parent.Children;
                int at = siblings.IndexOf(n);
                if (name == "following-sibling") o.AddRange(siblings.Skip(at + 1));
                else for (int k = at - 1; k >= 0; k--) o.Add(siblings[k]);
                return o;
            }
            case "following":
            case "preceding":
            {
                var top = n;
                while (top.Parent != null) top = top.Parent;
                var all = new List<XmlNode>();
                Descendants(top, all);
                Spend(all.Count);
                var ancestors = new HashSet<XmlNode>(AxisOf("ancestor", n));
                var at = n.Kind == XmlKind.Attribute ? n.Parent! : n;
                if (name == "following")
                {
                    double end = at.Order + 1 + CountBelow(at);
                    foreach (var x in all) if (x.Order >= end) o.Add(x);
                }
                else
                {
                    foreach (var x in all) if (x.Order < at.Order && !ancestors.Contains(x)) o.Add(x);
                    o.Reverse();
                }
                return o;
            }
            case "namespace": return Namespaces(n);
        }
        throw new Fail();
    }

    /// <summary>The namespace nodes of an element: its prefixes in scope, xml first, each with its namespace.</summary>
    static List<XmlNode> Namespaces(XmlNode n)
    {
        var o = new List<XmlNode>();
        if (n.Kind != XmlKind.Element) return o;
        var scope = new List<KeyValuePair<string, string>> { new("xml", ExcelXml.XmlNamespace) };
        var chain = new List<XmlNode>();
        for (var p = n; p != null; p = p.Parent) chain.Add(p);
        for (int k = chain.Count - 1; k >= 0; k--)
            foreach (var (prefix, ns) in chain[k].Declared)
            {
                int at = scope.FindIndex(pair => pair.Key == prefix);
                if (at >= 0) scope[at] = new(prefix, ns); else scope.Add(new(prefix, ns));
            }
        int i = 0;
        foreach (var (prefix, ns) in scope)
            if (ns.Length > 0) o.Add(new XmlNode(XmlKind.Namespace, n, ns) { Name = prefix, QName = prefix, Order = n.Order + ++i / 1024.0 });
        return o;
    }

    static readonly HashSet<string> ReverseAxes = ["ancestor", "ancestor-or-self", "preceding", "preceding-sibling"];
    static readonly HashSet<string> Axes =
        ["child", "attribute", "self", "parent", "descendant", "descendant-or-self", "ancestor", "ancestor-or-self", "following-sibling", "preceding-sibling", "following", "preceding", "namespace"];
    static readonly HashSet<string> NodeTypes = ["node", "text", "comment", "processing-instruction"];

    /// <summary>Keeps the nodes a predicate holds for, their places counted in the axis's order.</summary>
    static List<XmlNode> Filter(List<XmlNode> ns, Eval predicate)
    {
        Deep();
        var kept = new List<XmlNode>();
        for (int k = 0; k < ns.Count; k++)
        {
            Spend(1);
            object v = predicate(new Ctx(ns[k], k + 1, ns.Count));
            if (v is double d ? d == k + 1 : ToBoolean(v)) kept.Add(ns[k]);
        }
        return kept;
    }

    static bool Compare(string op, object a, object b)
    {
        if (a is List<XmlNode> || b is List<XmlNode>)
        {
            if (a is List<XmlNode> xs && b is List<XmlNode> ys)
            {
                foreach (var x in xs)
                {
                    string left = StringValue(x);
                    foreach (var y in ys) if (Compare(op, left, StringValue(y))) return true;
                }
                return false;
            }
            bool flip = a is not List<XmlNode>;
            var ns = (List<XmlNode>)(flip ? b : a);
            object other = flip ? a : b;
            // Against a logical value the nodes count as one: whether there are any. Each keeps its side.
            if (other is bool)
            {
                if (flip && op is not ("=" or "!=")) Departures++;
                return flip ? Compare(op, other, ToBoolean(ns)) : Compare(op, ToBoolean(ns), other);
            }
            foreach (var x in ns)
            {
                object s = other is double ? NumberOf(StringValue(x)) : StringValue(x);
                if (flip ? Compare(op, other, s) : Compare(op, s, other)) return true;
            }
            return false;
        }
        if (op is "=" or "!=")
        {
            bool same = a is bool || b is bool ? ToBoolean(a) == ToBoolean(b) : a is double || b is double ? ToNumber(a) == ToNumber(b) : (string)a == (string)b;
            return op == "=" ? same : !same;
        }
        double p = ToNumber(a), q = ToNumber(b);
        return op switch { "<" => p < q, ">" => p > q, "<=" => p <= q, _ => p >= q };
    }

    static object Arith(string op, object a, object b)
    {
        double x = ToNumber(a), y = ToNumber(b);
        return op switch { "+" => x + y, "-" => x - y, "*" => x * y, "div" => x / y, _ => x % y };
    }

    /// <summary>A text's characters, a pair of halves as one.</summary>
    static List<string> Characters(string s)
    {
        var characters = new List<string>(s.Length);
        for (int k = 0; k < s.Length; k++)
        {
            if (char.IsHighSurrogate(s[k]) && k + 1 < s.Length && char.IsLowSurrogate(s[k + 1])) { characters.Add(s.Substring(k, 2)); k++; }
            else characters.Add(s[k].ToString());
        }
        return characters;
    }

    /// <summary>To the nearest whole number, a half upwards.</summary>
    static double Round(double x)
    {
        double below = Math.Floor(x);
        return x - below >= 0.5 ? below + 1 : below;
    }

    /// <summary>The text before or after the first occurrence of a part; empty without one.</summary>
    static string Around(string x, string y, bool after)
    {
        int i = x.IndexOf(y, StringComparison.Ordinal);
        return i < 0 ? "" : after ? x[(i + y.Length)..] : x[..i];
    }

    static string NameOf(object v, Func<XmlNode, string> name) =>
        v is List<XmlNode> ns ? (ns.Count > 0 && ns[0].Kind is not (XmlKind.Text or XmlKind.Comment or XmlKind.Root) ? name(ns[0]) : "") : throw new Fail();

    /// <summary>The core functions, each with the least and the most arguments it takes.</summary>
    static readonly Dictionary<string, (int Min, int Max)> Arity = new(StringComparer.Ordinal)
    {
        ["last"] = (0, 0), ["position"] = (0, 0), ["count"] = (1, 1), ["id"] = (1, 1), ["local-name"] = (0, 1), ["namespace-uri"] = (0, 1), ["name"] = (0, 1), ["string"] = (0, 1),
        ["concat"] = (2, int.MaxValue), ["starts-with"] = (2, 2), ["contains"] = (2, 2), ["substring-before"] = (2, 2), ["substring-after"] = (2, 2), ["substring"] = (2, 3),
        ["string-length"] = (0, 1), ["normalize-space"] = (0, 1), ["translate"] = (3, 3), ["boolean"] = (1, 1), ["not"] = (1, 1), ["true"] = (0, 0), ["false"] = (0, 0), ["lang"] = (1, 1),
        ["number"] = (0, 1), ["sum"] = (1, 1), ["floor"] = (1, 1), ["ceiling"] = (1, 1), ["round"] = (1, 1),
    };

    static object Call(string name, Ctx c, object[] a)
    {
        // What a function of the node in hand works on when it is given nothing.
        object Subject() => a.Length > 0 ? a[0] : new List<XmlNode> { c.Node };
        switch (name)
        {
            case "last": return (double)c.Size;
            case "position": return (double)c.Pos;
            case "count": return a[0] is List<XmlNode> counted ? (double)counted.Count : throw new Fail();
            case "id": return new List<XmlNode>();
            case "local-name": return NameOf(Subject(), n => n.Name);
            case "namespace-uri": return NameOf(Subject(), n => n.Ns);
            case "name": return NameOf(Subject(), n => n.QName);
            case "string": return ToStr(Subject());
            case "concat": return string.Concat(a.Select(ToStr));
            case "starts-with": { string s = ToStr(a[0]), t = ToStr(a[1]); return s.StartsWith(t, StringComparison.Ordinal); }
            case "contains": { string s = ToStr(a[0]), t = ToStr(a[1]); return s.Contains(t, StringComparison.Ordinal); }
            case "substring-before": { string s = ToStr(a[0]), t = ToStr(a[1]); return Around(s, t, false); }
            case "substring-after": { string s = ToStr(a[0]), t = ToStr(a[1]); return Around(s, t, true); }
            case "substring":
            {
                var characters = Characters(ToStr(a[0]));
                double from = Round(ToNumber(a[1]));
                double to = a.Length < 3 ? double.PositiveInfinity : from + Round(ToNumber(a[2]));
                var text = new StringBuilder();
                for (int k = 0; k < characters.Count; k++)
                    if (k + 1 >= from && k + 1 < to) text.Append(characters[k]);
                return text.ToString();
            }
            case "string-length": return (double)Characters(ToStr(Subject())).Count;
            case "normalize-space":
            {
                var text = new StringBuilder();
                bool gap = false;
                foreach (char ch in ToStr(Subject()))
                {
                    bool space = ch is ' ' or '\t' or '\r' or '\n';
                    if (!space) text.Append(ch); else if (!gap) text.Append(' ');
                    gap = space;
                }
                return text.ToString().Trim(' ');
            }
            case "translate":
            {
                var from = Characters(ToStr(a[1]));
                var to = Characters(ToStr(a[2]));
                var text = new StringBuilder();
                foreach (string ch in Characters(ToStr(a[0])))
                {
                    int at = from.IndexOf(ch);
                    text.Append(at < 0 ? ch : at < to.Count ? to[at] : "");
                }
                return text.ToString();
            }
            case "boolean": return ToBoolean(a[0]);
            case "not": return !ToBoolean(a[0]);
            case "true": return true;
            case "false": return false;
            case "lang":
            {
                for (var n = c.Node; n != null; n = n.Parent)
                {
                    var at = n.Attrs.Find(x => x.Name == "lang" && x.Ns == ExcelXml.XmlNamespace);
                    if (at == null) continue;
                    string has = at.Value.ToLowerInvariant(), wanted = ToStr(a[0]).ToLowerInvariant();
                    return has.Split('-')[0] == wanted || has == wanted;
                }
                return false;
            }
            case "number": return ToNumber(Subject());
            case "sum":
            {
                if (a[0] is not List<XmlNode> ns) throw new Fail();
                double sum = 0;
                foreach (var n in ns) sum += NumberOf(StringValue(n));
                return sum;
            }
            case "floor": return Math.Floor(ToNumber(a[0]));
            case "ceiling": return Math.Ceiling(ToNumber(a[0]));
            case "round":
            {
                double x = ToNumber(a[0]);
                return double.IsFinite(x) ? Math.Floor(x + 0.5) : x;
            }
        }
        throw new Fail();
    }

    /// <summary>The reader: down through the grammar over the tokens, building what works the expression out.</summary>
    sealed class Parser(List<string> t)
    {
        int i;

        string? Peek(int k = 0) => i + k < t.Count ? t[i + k] : null;

        string Take() => i < t.Count ? t[i++] : throw new Fail();

        void Take(string token)
        {
            if (Peek() != token) throw new Fail();
            i++;
        }

        public Eval Compile()
        {
            var e = Expr();
            if (i < t.Count) throw new Fail();
            return e;
        }

        Eval Binary(Func<Eval> next, string[] ops, Func<string, object, object, object> apply)
        {
            var left = next();
            while (Peek() is { } op && Array.IndexOf(ops, op) >= 0)
            {
                i++;
                Eval l = left, r = next();
                // Both sides are worked out before the operator is applied, "and" and "or" too, as there.
                left = c =>
                {
                    Deep();
                    object a = l(c), b = r(c);
                    return apply(op, a, b);
                };
            }
            return left;
        }

        Eval Expr()
        {
            Deep();
            return Binary(And, ["or"], (_, a, b) => ToBoolean(a) || ToBoolean(b));
        }

        Eval And() => Binary(Equality, ["and"], (_, a, b) => ToBoolean(a) && ToBoolean(b));

        Eval Equality() => Binary(Relational, ["=", "!="], (op, a, b) => Compare(op, a, b));

        Eval Relational() => Binary(Additive, ["<", ">", "<=", ">="], (op, a, b) => Compare(op, a, b));

        Eval Additive() => Binary(Multiplicative, ["+", "-"], Arith);

        // * and the operators' names multiply after a value; elsewhere they are tests of names (*, div as an element).
        Eval Multiplicative()
        {
            var left = Unary();
            while (Peek() is "*" or "div" or "mod")
            {
                string op = t[i++];
                Eval l = left, r = Unary();
                left = c =>
                {
                    object a = l(c), b = r(c);
                    return Arith(op, a, b);
                };
            }
            return left;
        }

        Eval Unary()
        {
            if (Peek() != "-") return Union();
            Deep();
            i++;
            var u = Unary();
            return c =>
            {
                Deep();
                return -ToNumber(u(c));
            };
        }

        Eval Union()
        {
            var left = Path();
            while (Peek() == "|")
            {
                i++;
                Eval l = left, r = Path();
                left = c =>
                {
                    object a = l(c), b = r(c);
                    return a is List<XmlNode> x && b is List<XmlNode> y ? Ordered(x.Concat(y)) : throw new Fail();
                };
            }
            return left;
        }

        Eval Path()
        {
            string? token = Peek();
            if (token is "/" or "//")
            {
                Eval top = c =>
                {
                    var n = c.Node;
                    while (n.Parent != null) n = n.Parent;
                    return new List<XmlNode> { n };
                };
                string? next = Peek(1);
                if (token == "/" && !(next is "." or ".." or "@" or "*" || IsName(next)))
                {
                    i++;
                    return top;
                }
                if (token == "/")
                {
                    i++;
                    var first = StepOf();
                    return Relative(c => Ordered(((List<XmlNode>)top(c)).SelectMany(n => first(n))));
                }
                return Relative(top);
            }
            var primary = Primary();
            if (primary != null)
            {
                var v = primary;
                while (Peek() == "[")
                {
                    i++;
                    var p = Expr();
                    Take("]");
                    var before = v;
                    v = c => before(c) is List<XmlNode> x ? Filter(x, p) : throw new Fail();
                }
                return Relative(v);
            }
            var step = StepOf();
            return Relative(c => step(c.Node));
        }

        Eval Relative(Eval start)
        {
            var cur = start;
            while (Peek() is "/" or "//")
            {
                bool deep = t[i++] == "//";
                var s = StepOf();
                var before = cur;
                cur = c =>
                {
                    if (before(c) is not List<XmlNode> v) throw new Fail();
                    var from = deep ? Ordered(v.SelectMany(n => Axis("descendant-or-self", n))) : v;
                    return Ordered(from.SelectMany(n => s(n)));
                };
            }
            return cur;
        }

        Step StepOf()
        {
            if (Peek() == ".")
            {
                i++;
                return n => [n];
            }
            if (Peek() == "..")
            {
                i++;
                return n => n.Parent != null ? [n.Parent] : [];
            }
            string axis = "child";
            if (Peek() == "@")
            {
                i++;
                axis = "attribute";
            }
            else if (IsName(Peek()) && Peek(1) == "::")
            {
                axis = t[i];
                i += 2;
                if (!Axes.Contains(axis)) throw new Fail();
            }
            string test = Take();
            Func<XmlNode, bool> match;
            XmlKind principal = axis == "attribute" ? XmlKind.Attribute : axis == "namespace" ? XmlKind.Namespace : XmlKind.Element;
            if (NodeTypes.Contains(test) && Peek() == "(")
            {
                i++;
                string? target = null;
                if (test == "processing-instruction" && Peek() != ")")
                {
                    // the name in quotation marks (whatever token stands there loses its first and last character)
                    string literal = Take();
                    target = literal.Length >= 2 ? literal[1..^1] : "";
                }
                Take(")");
                match = test switch
                {
                    "node" => _ => true,
                    "text" => n => n.Kind == XmlKind.Text,
                    "comment" => n => n.Kind == XmlKind.Comment,
                    _ => n => n.Kind == XmlKind.Pi && (target == null || n.Name == target),
                };
            }
            else if (test == "*") match = n => n.Kind == principal;
            else if (test.EndsWith(":*", StringComparison.Ordinal))
            {
                string prefix = test[..^1];
                match = n => n.Kind == principal && n.QName.StartsWith(prefix, StringComparison.Ordinal);
            }
            else if (IsName(test)) match = n => n.Kind == principal && n.QName == test;
            else throw new Fail();
            var predicates = new List<Eval>();
            while (Peek() == "[")
            {
                i++;
                predicates.Add(Expr());
                Take("]");
            }
            bool reverse = ReverseAxes.Contains(axis);
            return n =>
            {
                var ns = Axis(axis, n).Where(match).ToList();
                foreach (var p in predicates) ns = Filter(ns, p);
                if (reverse) ns.Reverse();
                return ns;
            };
        }

        Eval? Primary()
        {
            string token = Peek() ?? throw new Fail();
            if (token == "$") throw new Fail();
            if (token == "(")
            {
                i++;
                var e = Expr();
                Take(")");
                return e;
            }
            if (token[0] is '"' or '\'')
            {
                i++;
                string s = token[1..^1];
                return _ => s;
            }
            if ((char.IsAsciiDigit(token[0]) || token[0] == '.') && token != "." && token != "..")
            {
                i++;
                double n = double.Parse(token, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
                return _ => n;
            }
            if (IsName(token) && Peek(1) == "(" && !NodeTypes.Contains(token))
            {
                i += 2;
                var args = new List<Eval>();
                while (Peek() != ")")
                {
                    args.Add(Expr());
                    if (Peek() == ",") i++;
                    else if (Peek() != ")") throw new Fail();
                }
                i++;
                if (!Arity.TryGetValue(token, out var arity) || args.Count < arity.Min || args.Count > arity.Max) throw new Fail();
                return c =>
                {
                    var a = new object[args.Count];
                    for (int k = 0; k < a.Length; k++) a[k] = args[k](c);
                    return Call(token, c, a);
                };
            }
            return null;
        }
    }
}
