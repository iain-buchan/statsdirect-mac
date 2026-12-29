#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace StatsDirect.Formulas;

/// <summary>
/// A regular expression as REGEXTEST, REGEXEXTRACT, REGEXREPLACE and a lookup with match mode 3 read it.
///
/// Excel's patterns are PCRE2's. This class reads the common part of them, which ECMAScript's patterns share, with
/// PCRE2's commonest constructs beside it: \d \s \w and their opposites by Unicode, \b and \B by those, \A \z \Z,
/// {,m}, and a leading (?i). It writes each as a pattern for .NET, construct by construct. A pattern beyond that part is
/// not calculated: Excel reads more.
///
/// In three things that the two grammars settle differently .NET does what PCRE2's documentation describes:
///  - a group inside a repeated group keeps what it last matched;
///  - a reference back to a group that took no part fails;
///  - a repeat ends when its group matches nothing.
/// Text with a character beyond the first 65,536 (an emoji) is not calculated: PCRE2 counts such a character as one
/// and .NET as two. A search that runs for half a second is given up, and the formula is not calculated.
/// </summary>
internal sealed class ExcelPattern
{
    public const string Beyond = "a regular expression beyond the part of Excel's patterns that is read here";
    public const string Wide = "a regular expression on text with a character beyond the first 65,536";
    public const string TooSlow = "a regular expression that takes too long";

    /// <summary>Why the last search on this thread was not made; the function that asked puts it on the workbook's list.</summary>
    [ThreadStatic] public static string? Refused;

    // PCRE2's \w and \s with its Unicode properties on.
    const string WordSet = @"\p{L}\p{N}\p{Mn}\p{Pc}";
    const string SpaceSet = @"\p{Z}\t-\r\x85\u180e";
    // The line ends that . ^ and $ stop at.
    const string Lines = @"\n\r\u2028\u2029";
    const string StartOfText = @"(?<![\s\S])", EndOfText = @"(?![\s\S])";
    const string Boundary = "(?:(?<=[" + WordSet + "])(?![" + WordSet + "])|(?<![" + WordSet + "])(?=[" + WordSet + "]))";
    const string NoBoundary = "(?:(?<=[" + WordSet + "])(?=[" + WordSet + "])|(?<![" + WordSet + "])(?![" + WordSet + "]))";
    static readonly TimeSpan Longest = TimeSpan.FromMilliseconds(500);
    static readonly int[] None = [];
    static readonly Dictionary<string, ExcelPattern?> cache = new(StringComparer.Ordinal);

    readonly Regex regex;

    /// <summary>
    /// The patterns whose search was given up in one calculation. They are not searched again in it, so that a column
    /// of such formulas costs one wait and not thousands. The next calculation tries them again: a pattern as read is
    /// kept for every workbook, and a search given up on a long text in one says nothing about a short text in
    /// another (Codex's review of 19080dc2, finding 24).
    /// </summary>
    internal sealed class GivenUp
    {
        public readonly HashSet<ExcelPattern> Patterns = [];
        /// <summary>
        /// Since the calculator last looked: a search was given up; a search was not made, its pattern having been
        /// given up on another text. A formula of the second kind may do well once that text has gone
        /// (Calculator.PatternsAgain).
        /// </summary>
        public bool Here, Before;
    }

    /// <summary>Those of the calculation under way on this thread.</summary>
    [ThreadStatic] internal static GivenUp? Now;

    bool GaveUp
    {
        get
        {
            if (Now == null || !Now.Patterns.Contains(this)) return false;
            return Now.Before = true;
        }
    }

    void GiveUp()
    {
        Now ??= new();
        Now.Patterns.Add(this);
        Now.Here = true;
        Refused = TooSlow;
    }

    /// <summary>The pattern's groups in brackets, counted from 1.</summary>
    public int Groups { get; }

    /// <summary>The numbers of the groups that have a name.</summary>
    public IReadOnlyDictionary<string, int> Names { get; }

    /// <summary>The pattern where a search starts, finding something: PCRE2's second look at a place where nothing was found to stand.</summary>
    readonly Lazy<Regex> longer;

    ExcelPattern(string net, RegexOptions options, int groups, IReadOnlyDictionary<string, int> names)
    {
        regex = new Regex(net, options, Longest);
        longer = new Lazy<Regex>(() => new Regex(@"\G(?:" + net + @")(?!\G)", options, Longest));
        Groups = groups;
        Names = names;
    }

    /// <summary>No character beyond the first 65,536, whole or in halves.</summary>
    public static bool Narrow(string s) => s.AsSpan().IndexOfAnyInRange('\uD800', '\uDFFF') < 0;

    /// <summary>The pattern, read once and kept (64 at most); null where it is not read here.</summary>
    public static ExcelPattern? Of(string pattern)
    {
        lock (cache)
        {
            if (cache.TryGetValue(pattern, out var known)) return known;
            var made = Read(pattern);
            if (cache.Count >= 64) cache.Clear();
            return cache[pattern] = made;
        }
    }

    static ExcelPattern? Read(string pattern)
    {
        if (!Narrow(pattern)) return null;
        bool caseless = pattern.StartsWith("(?i)", StringComparison.Ordinal);
        var reader = new Reader(caseless ? pattern[4..] : pattern, caseless);
        string? net = reader.Translate();
        if (net == null) return null;
        try
        {
            return new ExcelPattern(net, RegexOptions.CultureInvariant | (caseless ? RegexOptions.IgnoreCase : RegexOptions.None), reader.Groups, reader.Names);
        }
        catch (ArgumentException) { return null; }
    }

    /// <summary>
    /// The first match at or after a place: where it starts and ends, then where each group starts and ends (-1 for a
    /// group that took no part). An empty array for no match; null where the search is given up (Refused says why).
    /// </summary>
    public int[]? Exec(string s, int from) => Exec(regex, s, from);

    int[]? Exec(Regex regex, string s, int from)
    {
        if (GaveUp) { Refused = TooSlow; return null; }
        Match m;
        try { m = regex.Match(s, from); }
        catch (RegexMatchTimeoutException) { GiveUp(); return null; }
        if (!m.Success) return None;
        var spans = new int[2 * Groups + 2];
        spans[0] = m.Index;
        spans[1] = m.Index + m.Length;
        for (int g = 1; g <= Groups; g++)
        {
            var group = m.Groups[g];
            spans[2 * g] = group.Success ? group.Index : -1;
            spans[2 * g + 1] = group.Success ? group.Index + group.Length : -1;
        }
        return spans;
    }

    /// <summary>Whether the pattern is found anywhere in the text; null where the search is given up.</summary>
    public bool? Test(string s)
    {
        if (GaveUp) { Refused = TooSlow; return null; }
        try { return regex.IsMatch(s); }
        catch (RegexMatchTimeoutException) { GiveUp(); return null; }
    }

    /// <summary>
    /// Every match in order. After an empty match a longer one is looked for at the same place, and then the next from
    /// one character on. Null where the search is given up.
    /// </summary>
    public List<int[]>? All(string s, bool twice = true)
    {
        var all = new List<int[]>();
        long started = Environment.TickCount64;
        for (int at = 0; at <= s.Length;)
        {
            var m = Exec(s, at);
            if (m == null) return null;
            if (m.Length == 0) break;
            all.Add(m);
            if (twice && m[1] == m[0] && m[1] < s.Length)
            {
                var more = Exec(longer.Value, s, m[1]);
                if (more == null) return null;
                if (more.Length != 0) all.Add(m = more);
            }
            at = m[1] > m[0] ? m[1] : m[1] + 1;
            // Many matches, each found just in time: the whole search has its limit too.
            if ((all.Count & 255) == 0 && Environment.TickCount64 - started > 4 * Longest.TotalMilliseconds) { GiveUp(); return null; }
        }
        return all;
    }

    /// <summary>Reads a pattern by ECMAScript's grammar (flag u) with PCRE2's common constructs, and writes .NET's.</summary>
    sealed class Reader(string p, bool caseless)
    {
        readonly StringBuilder o = new();
        readonly Dictionary<string, int> names = new(StringComparer.Ordinal);
        int i;
        /// <summary>Groups being read one inside the other: beyond 200 the pattern is not read here, and no thread's stack is asked for more.</summary>
        int depth;
        bool dotAll, multiline, ignoreCase = caseless;

        public int Groups { get; private set; }

        public IReadOnlyDictionary<string, int> Names => names;

        public string? Translate() => Count() && Disjunction() && i == p.Length ? o.ToString() : null;

        /// <summary>The groups that keep what they match, and the names of those that have one. False for a name that is none, or given twice.</summary>
        bool Count()
        {
            bool inClass = false;
            for (int j = 0; j < p.Length; j++)
            {
                char c = p[j];
                if (c == '\\') { j++; continue; }
                if (inClass) { if (c == ']') inClass = false; continue; }
                if (c == '[') { inClass = true; if (j + 1 < p.Length && p[j + 1] == '^') j++; continue; }
                if (c != '(') continue;
                if (j + 1 >= p.Length || p[j + 1] != '?') { Groups++; continue; }
                if (j + 3 < p.Length && p[j + 2] == '<' && p[j + 3] != '=' && p[j + 3] != '!')
                {
                    int end = p.IndexOf('>', j + 3);
                    if (end < 0) return false;
                    string name = p[(j + 3)..end];
                    if (!IsName(name) || !names.TryAdd(name, ++Groups)) return false;
                }
            }
            return true;
        }

        static bool IsName(string name)
        {
            if (name.Length == 0 || !(char.IsLetter(name[0]) || name[0] is '_' or '$')) return false;
            foreach (char ch in name) if (!(char.IsLetterOrDigit(ch) || ch is '_' or '$')) return false;
            return true;
        }

        bool Disjunction()
        {
            for (;;)
            {
                while (i < p.Length && p[i] != '|' && p[i] != ')') if (!Term()) return false;
                if (i >= p.Length || p[i] != '|') return true;
                o.Append('|');
                i++;
            }
        }

        bool Term()
        {
            char c = p[i];
            switch (c)
            {
                case '^': i++; o.Append(multiline ? "(?<![^" + Lines + "])" : StartOfText); return NotRepeated();
                case '$': i++; o.Append(multiline ? "(?![^" + Lines + "])" : EndOfText); return NotRepeated();
                case '(': return Group();
                case '[': if (!Class()) return false; break;
                case '.': i++; o.Append(dotAll ? @"[\s\S]" : "[^" + Lines + "]"); break;
                case '\\':
                    if (!Escape(out bool assertion)) return false;
                    if (assertion) return NotRepeated();
                    break;
                // Nothing to repeat; and a bracket of these kinds alone is no pattern under flag u.
                case '*' or '+' or '?' or '{' or '}' or ']': return false;
                default: i++; Literal(c); break;
            }
            return Quantifier();
        }

        /// <summary>After an assertion nothing may repeat it.</summary>
        bool NotRepeated() => !(i < p.Length && p[i] is '*' or '+' or '?' or '{');

        static string Hex4(int code) => @"\u" + code.ToString("x4", CultureInfo.InvariantCulture);

        /// <summary>
        /// Letters that are one letter where capitals are set aside, in threes and fours: Unicode's simple case folding,
        /// which PCRE2 follows. .NET pairs a letter only with those that share its small letter, so the long s, the
        /// final sigma, the micro sign and their like are written out with their fellows. With these every letter of the
        /// first 65,536 is paired as PCRE2 pairs it (RegexTests.Letters).
        /// </summary>
        static readonly string[] Folds =
        [
            "Ss\u017F", "\u00B5\u039C\u03BC", "\u03A3\u03C2\u03C3", "\u0392\u03B2\u03D0", "\u0398\u03B8\u03D1\u03F4", "\u03A6\u03C6\u03D5", "\u03A0\u03C0\u03D6",
            "\u039A\u03BA\u03F0", "\u03A1\u03C1\u03F1", "\u0395\u03B5\u03F5", "\u0399\u03B9\u0345\u1FBE", "\u1E60\u1E61\u1E9B", "Kk\u212A", "\u00C5\u00E5\u212B",
            "\u03A9\u03C9\u2126", "\u0412\u0432\u1C80", "\u0414\u0434\u1C81", "\u041E\u043E\u1C82", "\u0421\u0441\u1C83", "\u0422\u0442\u1C84\u1C85",
            "\u042A\u044A\u1C86", "\u0462\u0463\u1C87", "\uA64A\uA64B\u1C88", "\u00DF\u1E9E", "\u01C4\u01C5\u01C6", "\u01C7\u01C8\u01C9", "\u01CA\u01CB\u01CC", "\u01F1\u01F2\u01F3",
            "\u0390\u1FD3", "\u03B0\u1FE3", "\uFB05\uFB06",
        ];

        void Literal(int code)
        {
            if (ignoreCase)
                foreach (string fold in Folds)
                    if (fold.Contains((char)code))
                    {
                        o.Append('[');
                        foreach (char member in fold) o.Append(Hex4(member));
                        o.Append(']');
                        return;
                    }
            o.Append(Hex4(code));
        }

        static bool IsJsSpace(char c) => c is ' ' or (>= '\t' and <= '\r') or '\u00a0' or '\u1680' or (>= '\u2000' and <= '\u200a') or '\u2028' or '\u2029' or '\u202f' or '\u205f' or '\u3000' or '\ufeff';

        /// <summary>* + ? and {2} {2,} {2,5}, PCRE2's {,5} too, with spaces inside the braces; then ? for the shortest match.</summary>
        bool Quantifier()
        {
            if (i >= p.Length) return true;
            char c = p[i];
            if (c is '*' or '+' or '?') { o.Append(c); i++; }
            else if (c == '{')
            {
                int j = i + 1;
                while (j < p.Length && IsJsSpace(p[j])) j++;
                int low0 = j;
                while (j < p.Length && char.IsAsciiDigit(p[j])) j++;
                string low = p[low0..j];
                while (j < p.Length && IsJsSpace(p[j])) j++;
                bool comma = j < p.Length && p[j] == ',';
                string high = "";
                if (comma)
                {
                    j++;
                    while (j < p.Length && IsJsSpace(p[j])) j++;
                    int high0 = j;
                    while (j < p.Length && char.IsAsciiDigit(p[j])) j++;
                    high = p[high0..j];
                    while (j < p.Length && IsJsSpace(p[j])) j++;
                }
                // Any other { is not read here.
                if (j >= p.Length || p[j] != '}' || (low.Length == 0 && (!comma || high.Length == 0))) return false;
                if (low.Length > 9 || high.Length > 9) return false;
                int least = low.Length == 0 ? 0 : int.Parse(low, CultureInfo.InvariantCulture);
                if (high.Length > 0 && int.Parse(high, CultureInfo.InvariantCulture) < least) return false;
                o.Append('{').Append(least);
                if (comma) o.Append(',').Append(high);
                o.Append('}');
                i = j + 1;
            }
            else return true;
            if (i < p.Length && p[i] == '?') { o.Append('?'); i++; }
            return !(i < p.Length && p[i] is '*' or '+' or '?' or '{');
        }

        bool At(int at, string text) => string.CompareOrdinal(p, at, text, 0, text.Length) == 0;

        bool Group()
        {
            if (++depth > 200 || !System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack()) return false;
            bool wasDotAll = dotAll, wasMultiline = multiline, wasCase = ignoreCase, assertion = false;
            if (At(i, "(?"))
            {
                if (At(i + 2, ":")) { o.Append("(?:"); i += 3; }
                else if (At(i + 2, "=")) { o.Append("(?="); i += 3; assertion = true; }
                else if (At(i + 2, "!")) { o.Append("(?!"); i += 3; assertion = true; }
                else if (At(i + 2, "<=")) { o.Append("(?<="); i += 4; assertion = true; }
                else if (At(i + 2, "<!")) { o.Append("(?<!"); i += 4; assertion = true; }
                else if (At(i + 2, "<"))
                {
                    // A group with a name is written as a group with a number: .NET numbers its named groups last.
                    int end = p.IndexOf('>', i + 3);
                    if (end < 0) return false;
                    o.Append('(');
                    i = end + 1;
                }
                else if (!Modifiers()) return false;
            }
            else { o.Append('('); i++; }
            if (!Disjunction() || i >= p.Length || p[i] != ')') return false;
            i++;
            o.Append(')');
            dotAll = wasDotAll; multiline = wasMultiline; ignoreCase = wasCase;
            depth--;
            return assertion ? NotRepeated() : Quantifier();
        }

        /// <summary>
        /// (?ims-ims: the modifiers for the group they open. i goes to .NET as it is. s and m are kept here,
        /// since . ^ and $ are written out in full.
        /// </summary>
        bool Modifiers()
        {
            int j = i + 2;
            string on = "", off = "";
            while (j < p.Length && p[j] is 'i' or 'm' or 's') on += p[j++];
            if (j < p.Length && p[j] == '-')
            {
                j++;
                while (j < p.Length && p[j] is 'i' or 'm' or 's') off += p[j++];
            }
            if (j >= p.Length || p[j] != ':' || on.Length + off.Length == 0) return false;
            foreach (char flag in "ims")
            {
                int times = 0;
                foreach (char ch in on + off) if (ch == flag) times++;
                if (times > 1) return false;
            }
            if (on.Contains('s')) dotAll = true;
            if (off.Contains('s')) dotAll = false;
            if (on.Contains('m')) multiline = true;
            if (off.Contains('m')) multiline = false;
            if (on.Contains('i')) ignoreCase = true;
            if (off.Contains('i')) ignoreCase = false;
            o.Append(on.Contains('i') ? "(?i:" : off.Contains('i') ? "(?-i:" : "(?:");
            i = j + 1;
            return true;
        }

        /// <summary>An escape outside square brackets.</summary>
        bool Escape(out bool assertion)
        {
            assertion = false;
            if (i + 1 >= p.Length) return false;
            char e = p[i + 1];
            switch (e)
            {
                case 'd': o.Append(@"\p{Nd}"); i += 2; return true;
                case 'D': o.Append(@"\P{Nd}"); i += 2; return true;
                case 's': o.Append('[').Append(SpaceSet).Append(']'); i += 2; return true;
                case 'S': o.Append("[^").Append(SpaceSet).Append(']'); i += 2; return true;
                case 'w': o.Append('[').Append(WordSet).Append(']'); i += 2; return true;
                case 'W': o.Append("[^").Append(WordSet).Append(']'); i += 2; return true;
                case 'b': o.Append(Boundary); i += 2; assertion = true; return true;
                case 'B': o.Append(NoBoundary); i += 2; assertion = true; return true;
                case 'A': o.Append(StartOfText); i += 2; assertion = true; return true;
                case 'z': o.Append(EndOfText); i += 2; assertion = true; return true;
                case 'Z': o.Append(@"(?=(?:\r\n|[\n\r])?(?![\s\S]))"); i += 2; assertion = true; return true;
                case 'p' or 'P':
                    if (!Property(out string set)) return false;
                    o.Append(set);
                    return true;
                case 'k':
                {
                    if (!At(i + 2, "<")) return false;
                    int end = p.IndexOf('>', i + 3);
                    if (end < 0 || !names.TryGetValue(p[(i + 3)..end], out int number)) return false;
                    o.Append(@"(?:\").Append(number).Append(')');
                    i = end + 1;
                    return true;
                }
                case >= '1' and <= '9':
                {
                    int j = i + 1;
                    while (j < p.Length && char.IsAsciiDigit(p[j])) j++;
                    if (j - i - 1 > 9) return false;
                    int number = int.Parse(p.AsSpan(i + 1, j - i - 1), CultureInfo.InvariantCulture);
                    if (number > Groups) return false;
                    o.Append(@"(?:\").Append(number).Append(')');
                    i = j;
                    return true;
                }
            }
            if (!Character(false, out int code)) return false;
            Literal(code);
            return true;
        }

        /// <summary>\p{L} and \P{L}: Unicode's general categories by their short names, which .NET has too.</summary>
        bool Property(out string set)
        {
            set = "";
            if (!At(i + 2, "{")) return false;
            int end = p.IndexOf('}', i + 3);
            if (end < 0) return false;
            string name = p[(i + 3)..end];
            if (Array.IndexOf(Categories, name) < 0) return false;
            // Without regard to capitals PCRE2 takes a capital for a small letter here and .NET does not.
            if (ignoreCase && name is "Lu" or "Ll" or "Lt") return false;
            set = @"\" + p[i + 1] + "{" + name + "}";
            i = end + 1;
            return true;
        }

        static readonly string[] Categories =
        [
            "L", "Lu", "Ll", "Lt", "Lm", "Lo", "M", "Mn", "Mc", "Me", "N", "Nd", "Nl", "No", "P", "Pc", "Pd", "Ps", "Pe", "Pi", "Pf", "Po",
            "S", "Sm", "Sc", "Sk", "So", "Z", "Zs", "Zl", "Zp", "C", "Cc", "Cf", "Cs", "Co", "Cn",
        ];

        /// <summary>An escape that stands for one character, at the backslash; inside square brackets \b and \- are two more.</summary>
        bool Character(bool inClass, out int code)
        {
            code = 0;
            char e = p[i + 1];
            switch (e)
            {
                case 'f': code = 12; i += 2; return true;
                case 'n': code = 10; i += 2; return true;
                case 'r': code = 13; i += 2; return true;
                case 't': code = 9; i += 2; return true;
                case 'v': code = 11; i += 2; return true;
                case '0':
                    if (i + 2 < p.Length && char.IsAsciiDigit(p[i + 2])) return false;
                    i += 2;
                    return true;
                case 'c':
                    if (i + 2 >= p.Length || !char.IsAsciiLetter(p[i + 2])) return false;
                    code = p[i + 2] % 32;
                    i += 3;
                    return true;
                case 'x':
                    if (At(i + 2, "{"))
                    {
                        int end = p.IndexOf('}', i + 3);
                        if (end < 0 || end == i + 3 || end - i - 3 > 6 || !Hex(i + 3, end - i - 3, out code)) return false;
                        i = end + 1;
                        // A character beyond the first 65,536, whole or as two halves, is not read here.
                        return code < 0xD800 || (code > 0xDFFF && code <= 0xFFFF);
                    }
                    if (!Hex(i + 2, 2, out code)) return false;
                    i += 4;
                    return true;
                case '^' or '$' or '\\' or '.' or '*' or '+' or '?' or '(' or ')' or '[' or ']' or '{' or '}' or '|' or '/':
                    code = e; i += 2; return true;
                case 'b' when inClass: code = 8; i += 2; return true;
                case '-' when inClass: code = '-'; i += 2; return true;
            }
            return false;
        }

        bool Hex(int at, int length, out int code)
        {
            code = 0;
            if (at + length > p.Length) return false;
            for (int j = at; j < at + length; j++)
            {
                if (!char.IsAsciiHexDigit(p[j])) return false;
                code = code * 16 + Convert.ToInt32(p[j].ToString(), 16);
            }
            return true;
        }

        enum Kind { Char, Range, Set, NotSpace, NotWord }

        readonly record struct Item(Kind Kind, int Low = 0, int High = 0, string? Set = null);

        /// <summary>
        /// Square brackets; a set (\d, \p{L}) is no end of a range. Excel reads PCRE2's extended brackets, in which a
        /// bracket inside starts another set and --, &amp;&amp;, || and ~~ put sets together: such brackets are not
        /// read here, nor those that start with ].
        /// </summary>
        bool Class()
        {
            i++;
            bool negated = i < p.Length && p[i] == '^';
            if (negated) i++;
            if (i < p.Length && p[i] == ']') return false;
            var items = new List<Item>();
            var atom = new List<Item>();
            for (;;)
            {
                if (i >= p.Length) return false;
                if (p[i] == ']') { i++; break; }
                atom.Clear();
                if (!ClassAtom(atom)) return false;
                items.AddRange(atom);
                if (i + 1 >= p.Length || p[i] != '-' || p[i + 1] == ']') continue;
                i++;
                atom.Clear();
                if (!ClassAtom(atom)) return false;
                Item low = items[^1], high = atom[0];
                if (low.Kind != Kind.Char || high.Kind != Kind.Char || low.Low > high.Low) return false;
                items[^1] = new Item(Kind.Range, low.Low, high.Low);
                for (int k = 1; k < atom.Count; k++) items.Add(atom[k]);
            }
            var body = new StringBuilder();
            bool notSpace = false, notWord = false;
            if (ignoreCase)
                foreach (string fold in Folds)
                {
                    bool inside = false;
                    foreach (var item in items)
                        foreach (char member in fold)
                            inside |= item.Kind == Kind.Char ? item.Low == member : item.Kind == Kind.Range && item.Low <= member && member <= item.High;
                    if (inside) body.Append(string.Concat(fold.Select(member => Hex4(member))));
                }
            foreach (var item in items)
                switch (item.Kind)
                {
                    case Kind.Char: body.Append(Hex4(item.Low)); break;
                    case Kind.Range: body.Append(Hex4(item.Low)).Append('-').Append(Hex4(item.High)); break;
                    case Kind.Set: body.Append(item.Set); break;
                    case Kind.NotSpace: notSpace = true; break;
                    case Kind.NotWord: notWord = true; break;
                }
            if (!notSpace && !notWord)
            {
                o.Append(negated ? "[^" : "[").Append(body).Append(']');
                return true;
            }
            // \S and \W inside the brackets are sets of what is not there, which .NET's brackets cannot hold: one
            // character that is any of the parts, or none of them.
            var parts = new List<string>();
            if (body.Length > 0) parts.Add("[" + body + "]");
            if (notSpace) parts.Add("[^" + SpaceSet + "]");
            if (notWord) parts.Add("[^" + WordSet + "]");
            string any = string.Join("|", parts);
            o.Append(negated ? "(?:(?!" + any + @")[\s\S])" : "(?:" + any + ")");
            return true;
        }

        /// <summary>One member of the brackets; \s and \w are several, as the rewrite writes them out.</summary>
        bool ClassAtom(List<Item> atom)
        {
            char c = p[i];
            if (c == '[' || (c is '-' or '&' or '|' or '~' && i + 1 < p.Length && p[i + 1] == c)) return false;
            if (c != '\\') { atom.Add(new Item(Kind.Char, c)); i++; return true; }
            if (i + 1 >= p.Length) return false;
            switch (p[i + 1])
            {
                case 'd': atom.Add(new Item(Kind.Set, Set: @"\p{Nd}")); i += 2; return true;
                case 'D': atom.Add(new Item(Kind.Set, Set: @"\P{Nd}")); i += 2; return true;
                case 's':
                    atom.Add(new Item(Kind.Set, Set: @"\p{Z}"));
                    atom.Add(new Item(Kind.Range, '\t', '\r'));
                    atom.Add(new Item(Kind.Char, 0x85));
                    atom.Add(new Item(Kind.Char, 0x180e));
                    i += 2;
                    return true;
                case 'w':
                    foreach (string set in (string[])[@"\p{L}", @"\p{N}", @"\p{Mn}", @"\p{Pc}"]) atom.Add(new Item(Kind.Set, Set: set));
                    i += 2;
                    return true;
                case 'S': atom.Add(new Item(Kind.NotSpace)); i += 2; return true;
                case 'W': atom.Add(new Item(Kind.NotWord)); i += 2; return true;
                case 'p' or 'P':
                    if (!Property(out string named)) return false;
                    atom.Add(new Item(Kind.Set, Set: named));
                    return true;
            }
            if (!Character(true, out int code)) return false;
            atom.Add(new Item(Kind.Char, code));
            return true;
        }
    }
}
