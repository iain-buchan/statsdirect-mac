#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

namespace StatsDirect.Formulas;

/// <summary>
/// The order of text, and when two texts are the same.
///
/// Excel orders text as a language does, not by character codes: "é" comes before "f", and "_" before "a". The
/// rules here were measured in Excel (Tests/excel-text.txt holds its answers for 451 texts, each against each):
///
/// - the order (&lt;, &gt;, SORT, SORTBY, lookups that are not exact, a test such as "&gt;m") is en-US's, without
///   regard to case and with regard to accents; ß counts as ss, and the long ſ as s; soft hyphens and characters of
///   no width are passed over, except that a text with only those after its end comes after the text without them.
///   This was seen in Excel for Mac alone, so an answer that rests on such a character is unsure;
/// - =, &lt;&gt;, COUNTIF and its kin, UNIQUE, XLOOKUP and XMATCH take two texts as the same when that order does: x² is
///   x2, a wide Ａ is A, and a space that does not break is a space (SameKey);
/// - in a pattern (* and ?) and in SEARCH two characters are the same when the order has them equal (SameLetter);
/// - MATCH, VLOOKUP and HLOOKUP ask for as many characters as well (SameForLookup).
///
/// Two familiar characters that stand elsewhere in Excel for Windows are the micro sign (µ, U+00B5, the one in units) and the space that
/// does not break (U+00A0). Here, as in Excel for Mac, µ is the Greek μ, which comes after z, and such a space is a
/// space. Excel for Windows takes each for a character of its own, the same as no other: µ comes after the signs and
/// before the digits, such a space after the space (its answers to 121 formulas, 29 December 2026, are in
/// Tests/WindowsTextTests.cs). The order here is one for both platforms. What either character changes in Excel for
/// Windows is for viewing only (HoldsApart). Other measured differences include width, compatibility
/// forms, kana and letter combinations. WindowsKey checks for an alternative grouping only. It
/// never changes the value displayed, the order used for lookup or a cache key for the worksheet.
///
/// Text of printable ASCII characters, nearly all there is, is ordered by a table of 69 places and never leaves
/// this file. Other text is ordered by the system's language data through .NET (ICU on macOS and
/// Windows). Without that data (.NET's invariant mode) such
/// text is ordered by character codes without regard to case, and every answer that rests on it is unsure.
///
/// Where Excel may order two texts otherwise, the comparison is counted in <see cref="Value.Unsure"/> and the
/// formula's result is for viewing only. Microsoft documents that Excel's sort passes over hyphens and
/// apostrophes, and lists the other signs in an order that is not this one; which holds has not been seen in
/// Excel here. So an order is sure only where it turns on letters and digits: see <see cref="Compare"/>.
/// </summary>
internal static class TextOrder
{
    /// <summary>
    /// The place of each printable ASCII character in en-US's order, from 1; 0 for any other character. A space is
    /// first, then the signs (_ - , ; : ! ? . ' " ( ) [ ] { } @ * / \ &amp; # % ` ^ + &lt; = &gt; | ~ $), then the
    /// digits from 34, then the letters from 44, a capital with its small letter. The test "the order of text" holds the
    /// table to Excel's order of the same characters.
    /// </summary>
    static ReadOnlySpan<byte> Places =>
    [
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        1, 7, 11, 23, 33, 24, 22, 10, 12, 13, 19, 27, 4, 3, 9, 20,
        34, 35, 36, 37, 38, 39, 40, 41, 42, 43,
        6, 5, 28, 29, 30, 8, 18,
        44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 69,
        14, 21, 15, 26, 2, 25,
        44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 69,
        16, 31, 17, 32, 0,
    ];

    const int Space = 1, FirstDigit = 34, FirstLetter = 44;
    const CompareOptions Options = CompareOptions.IgnoreCase | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth;

    static readonly CompareInfo? english = Find();

    static CompareInfo? Find()
    {
        try
        {
            var info = CultureInfo.GetCultureInfo("en-US").CompareInfo;
            // Without the system's language data every culture orders by character codes.
            return info.Compare("é", "f", Options) < 0 && info.Compare("a", "B", Options) < 0 ? info : null;
        }
        catch (CultureNotFoundException) { return null; }
    }

    /// <summary>Whether text beyond printable ASCII is ordered by the system's language data.</summary>
    public static bool Linguistic => english != null;

    /// <summary>The place of a character in the table of printable ASCII; 0 for any other.</summary>
    public static int PlaceOf(char ch) => ch < 128 ? Places[ch] : 0;

    /// <summary>Whether a text holds printable ASCII characters only: then the table orders it.</summary>
    public static bool IsPlain(string s) => s.AsSpan().IndexOfAnyExceptInRange(' ', '~') < 0;

    /// <summary>
    /// The order of two texts: below 0, 0 or above. Where Excel may order them otherwise the comparison is counted
    /// (<see cref="Value.Unsure"/>). The order is sure where the first difference is between two letters, two
    /// digits, a digit and a letter, or a space and a letter; where one text is the start of the other; and, beyond
    /// ASCII, where both texts hold nothing but letters of Latin, Greek and Cyrillic writing with their accents,
    /// digits and spaces. It is unsure where a sign decides, or a space against a digit (Microsoft lists the
    /// digits before the space), or other writing.
    /// </summary>
    public static int Compare(string a, string b)
    {
        int c = Order(a, b, out bool sure);
        if (!sure) Value.Unsure++;
        return c;
    }

    /// <summary>
    /// Whether it is in doubt that two texts are the same, whatever their order: where one holds a character that is
    /// passed over, and where they are the same here and not in Excel for Windows.
    /// </summary>
    public static bool SameInDoubt(string a, string b) =>
        !(IsPlain(a) && IsPlain(b)) && (HoldsPassedOver(a) || HoldsPassedOver(b) || ApartOnWindows(a, b) || JoinedOnWindows(a, b));

    const char Micro = '\u00b5', FirmSpace = '\u00a0';

    // Excel for Windows distinguishes the following compatibility forms, and
    // the digits of different scripts. Test only when two actual keys compare
    // equal here. For instance, using one script throughout is unambiguous.
    // WindowsTextTests and the paired character panel in TextOrderTests
    // include the exceptions within the same blocks (e.g. the kana marks).
    static bool Separate(char ch) => ch >= 128 && (char.IsDigit(ch) || char.IsSurrogate(ch) || ch is
        Micro or FirmSpace or 'ª' or 'º' or '¹' or '²' or '³' or 'ſ' or 'ẛ' or 'ŀ' or 'Ŀ' or 'ˤ' or '\u2011'
        or >= '\u03d0' and <= '\u03d6' or >= '\u03f0' and <= '\u03f2' or 'ϴ' or 'Ϲ'
        or '\u0f0c' or '\u10fc' or '\u1d44' or '\u1d45' or '\u1d5e'
        or >= '\u1d62' and <= '\u1d6a' or '\u1dbf'
        or >= '\u2070' and <= '\u209f' // superscripts and subscripts
        or >= '\u2100' and <= '\u214f' and not ('Ω' or 'K' or 'Å' or 'ℼ')
        or >= '\u2160' and <= '\u2188' or >= '\u2460' and <= '\u24ff'
        or '\u2c7c' or '\u3036' or >= '\u3038' and <= '\u303a'
        or >= '\u3041' and <= '\u3096' or >= '\u30a1' and <= '\u30fa'
        or >= '\u3131' and <= '\u318e' or >= '\u3192' and <= '\u319f'
        or >= '\u3200' and <= '\u32ff' and not '\u3246'
        or '\ua69c' or '\ua69d' or '\ua7f8' or '\ua7f9' or '\uab5c' or '\uab5e' or '\uab69'
        or '\ufa2e' or '\ufa2f' or >= '\ufa6b' and <= '\ufa6d'
        or >= '\ufacf' and <= '\ufad1' or >= '\ufad5' and <= '\ufad7'
        or >= '\ufb20' and <= '\ufb28'
        or >= '\ufe10' and <= '\ufe18' or >= '\ufe31' and <= '\ufe57'
        or >= '\ufe59' and <= '\ufe61' or >= '\ufe68' and <= '\ufe6b'
        or >= '\uff01' and <= '\uffef' and not ('\uff70' or '\uff9e' or '\uff9f'));

    public static bool HoldsApart(ReadOnlySpan<char> s)
    {
        if (s.IndexOfAnyExceptInRange('\0', '\x7f') < 0) return false;
        foreach (char ch in s) if (Separate(ch)) return true;
        return false;
    }

    // A Windows match may be absent from the worksheet's hash bucket. In
    // particular, ae and æ are distinct here but equal in an Excel equality test.
    public static bool MayJoinOnWindows(string text) =>
        !IsPlain(text) && (text.AsSpan().IndexOfAny("æÆœŒþÞ") >= 0 || HasMark(text));

    // An ordinary ASCII spelling can overlap an expansion only at one of
    // these three pairs. A single ligature in a large column must not turn
    // unrelated code lookups into a scan of the whole range.
    public static bool CheckOtherRows(string key, bool mayJoin) =>
        IsPlain(key) ? mayJoin && (key.Contains("ae", StringComparison.OrdinalIgnoreCase)
            || key.Contains("oe", StringComparison.OrdinalIgnoreCase) || key.Contains("th", StringComparison.OrdinalIgnoreCase))
            : mayJoin || MayJoinOnWindows(key);

    internal static string WindowsKey(string text)
    {
        if (IsPlain(text)) return text.ToLowerInvariant();
        string expanded = text.Replace("æ", "ae").Replace("Æ", "ae").Replace("œ", "oe")
            .Replace("Œ", "oe").Replace("þ", "th").Replace("Þ", "th");
        // A base with several accents also compares equal when the same
        // accents were applied in a different sequence.
        string decomposed = Normal(expanded, NormalizationForm.FormD);
        return SameKey(OrderedMarks(decomposed) ?? expanded);
    }

    // SEARCH and wildcard matching work on individual characters. Reordering
    // adjacent marks leaves both the length and every starting position intact.
    internal static string? OrderedMarks(ReadOnlySpan<char> text)
    {
        if (text.Length < 2 || text.IndexOfAnyExceptInRange('\0', '\u02ff') < 0) return null;
        char[]? chars = null;
        for (int start = 0; start < text.Length;)
        {
            if (!Mark(text[start])) { start++; continue; }
            int end = start + 1;
            while (end < text.Length && Mark(text[end])) end++;
            if (end - start > 1) Array.Sort(chars ??= text.ToArray(), start, end - start);
            start = end;
        }
        return chars == null ? null : new string(chars);

        static bool Mark(char c) => char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
    }

    internal static bool JoinedOnWindows(string a, string b) =>
        (MayJoinOnWindows(a) || MayJoinOnWindows(b)) && !Criteria.Equals(a, b) && WindowsKey(a) == WindowsKey(b);

    // Compare the positions and forms of the exceptional characters. A key
    // containing exactly the same form in both texts stays eligible.
    static bool SameForms(string a, string b)
    {
        int i = 0, j = 0;
        while (true)
        {
            while (i < a.Length && !Separate(a[i])) i++;
            while (j < b.Length && !Separate(b[j])) j++;
            if (i == a.Length || j == b.Length) return i == a.Length && j == b.Length;
            if (i != j || char.ToUpperInvariant(a[i++]) != char.ToUpperInvariant(b[j++])) return false;
        }
    }

    public static bool ApartOnWindows(string a, string b) =>
        !string.Equals(a, b) && (HoldsApart(a) || HoldsApart(b)) && !SameForms(a, b) && Criteria.Equals(a, b);

    /// <summary>
    /// A text with a sign in the place of each of the two characters that comes where Excel for Windows has it: $, the last
    /// before the digits, for µ, and _, the first after the space, for a space that does not break. No text that holds $ or
    /// _ itself is mistaken for it: the order has the two texts equal, or both hold letters, digits and spaces only.
    /// </summary>
    static string Apart(string s) => s.Replace(Micro, '$').Replace(FirmSpace, '_');

    /// <summary>Whether two texts differ first in two characters of printable ASCII: those decide, whatever follows.</summary>
    static bool DecidedInPlain(string a, string b)
    {
        for (int i = 0; i < a.Length && i < b.Length; i++)
        {
            if (a[i] == b[i]) continue;
            int x = PlaceOf(a[i]), y = PlaceOf(b[i]);
            if (x == 0 || y == 0) return false;
            if (x != y) return true;
        }
        return false;
    }

    /// <summary>Whether a text holds a character that the order passes over: a soft hyphen, one of no width, a control character.</summary>
    public static bool HoldsPassedOver(string s)
    {
        if (IsPlain(s)) return false;
        foreach (char c in s)
            if (PassedOver(c)) return true;
        return false;
    }

    /// <summary>The characters without a weight of their own in Unicode's order. Tab, line feed and the like have one.</summary>
    static bool PassedOver(char c) =>
        c < ' ' ? c is < '\t' or > '\r' :
        c >= '\u007f' && (c is '\u034f' or >= '\ufe00' and <= '\ufe0f' || (c != '\u0085' && char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Control));

    static int Order(string a, string b, out bool sure)
    {
        sure = true;
        var places = Places;
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
        {
            char x = a[i], y = b[i];
            if (x >= 128 || y >= 128) return Other(a, b, out sure);
            int px = places[x], py = places[y];
            if (px == 0 || py == 0) return Other(a, b, out sure);
            if (px == py) continue;
            // Each printable ASCII character has a weight of its own in the order, so the first difference decides,
            // whatever follows.
            sure = (px >= FirstDigit && py >= FirstDigit) || (px == Space && py >= FirstLetter) || (py == Space && px >= FirstLetter);
            return px < py ? -1 : 1;
        }
        // One text is the start of the other. The shorter comes first, unless the rest holds what the order
        // passes over or weighs after the letters (an accent).
        string longer = a.Length > n ? a : b;
        if (longer.AsSpan(n).IndexOfAnyExceptInRange(' ', '~') >= 0) return Other(a, b, out sure);
        return a.Length.CompareTo(b.Length);
    }

    /// <summary>The order of two texts of which one holds something beyond printable ASCII.</summary>
    static int Other(string a, string b, out bool sure)
    {
        sure = true;
        if (string.Equals(a, b)) return 0;
        string x = Spelt(a), y = Spelt(b);
        int c = ByLanguage(x, y);
        // µ and a space that does not break: sure where the two texts stand alike in Excel for Windows.
        bool alike = DecidedInPlain(a, b) ||
            (c == 0 ? !ApartOnWindows(a, b) :
            (!(HoldsApart(a) || HoldsApart(b)) || ByLanguage(Apart(x), Apart(y)) == c) && !OrderMayChange(a, b));
        // Excel goes through the two letter by letter first: a text that is the start of another comes before it, also
        // where the rest is passed over.
        if (c == 0 && a.Length != b.Length && (a.Length < b.Length ? b.StartsWith(a, StringComparison.OrdinalIgnoreCase) : a.StartsWith(b, StringComparison.OrdinalIgnoreCase)))
            c = a.Length < b.Length ? -1 : 1;
        sure = alike && !HoldsPassedOver(a) && !HoldsPassedOver(b) && (c == 0 || (english != null && Words(a, b)));
        return c;
    }

    // Equality has its own test (SameInDoubt). Order can also change
    // between two accents on one base, or across the Windows expansions.
    static bool OrderMayChange(string a, string b)
    {
        if (a.AsSpan().IndexOfAny("ſẛþÞıİŀĿ") >= 0 || b.AsSpan().IndexOfAny("ſẛþÞıİŀĿ") >= 0) return true;
        if (JoinedOnWindows(a, b)) return true;
        if (IsPlain(a) || IsPlain(b)) return false;
        if (english == null || english.Compare(a, b, Options | CompareOptions.IgnoreNonSpace) != 0) return false;
        // The desktops agree on a single acute versus a single diaeresis
        // in the same place, including Zoé and Zoë. Ring, macron and tilde
        // can change order. Do not extend the exception to stacked marks.
        string x = Normal(a, NormalizationForm.FormD), y = Normal(b, NormalizationForm.FormD);
        int mark = x.IndexOfAny(['\u0301', '\u0308']);
        return mark < 0 || x.Length != y.Length || x[mark] == y[mark] || y[mark] is not ('\u0301' or '\u0308')
            || !x.AsSpan(0, mark).Equals(y.AsSpan(0, mark), StringComparison.OrdinalIgnoreCase)
            || !x.AsSpan(mark + 1).Equals(y.AsSpan(mark + 1), StringComparison.OrdinalIgnoreCase)
            || HasMark(x.Remove(mark, 1));
    }

    static int ByLanguage(string a, string b) =>
        english != null ? Math.Sign(english.Compare(a, b, Options)) : Math.Sign(string.Compare(a, b, StringComparison.OrdinalIgnoreCase));

    /// <summary>What Excel takes otherwise than the language data: ß is ss, and the long ſ is s, also with a dot above it.</summary>
    static string Spelt(string s) => s.AsSpan().IndexOfAny("ßẞſẛ") < 0 ? s : s.Replace("ß", "ss").Replace("ẞ", "ss").Replace('ſ', 's').Replace('ẛ', 'ṡ');

    /// <summary>
    /// Whether two texts hold nothing but letters of Latin, Greek and Cyrillic writing with their accents, digits
    /// and spaces, and not both a space and a digit: languages agree on the order of those.
    /// </summary>
    static bool Words(string a, string b)
    {
        bool space = false, digit = false;
        return Words(a, ref space, ref digit) && Words(b, ref space, ref digit) && !(space && digit);
    }

    static bool Words(string s, ref bool space, ref bool digit)
    {
        foreach (char ch in s)
        {
            if (ch is ' ' or FirmSpace) space = true;
            else if (char.IsAsciiDigit(ch)) digit = true;
            else if (ch < 128) { if (!char.IsAsciiLetter(ch)) return false; }
            else if (ch is >= '\u0300' and <= '\u036f') { }
            else if (!((ch < '\u0530' || ch is >= '\u1e00' and <= '\u1fff') && char.IsLetter(ch))) return false;
        }
        return true;
    }

    /// <summary>
    /// A number that is the same for any two texts the order has equal: for tables of texts
    /// (<see cref="FirstIndex"/>).
    /// </summary>
    public static int Hash(string s) =>
        english != null ? english.GetHashCode(Spelt(s), Options) : StringComparer.OrdinalIgnoreCase.GetHashCode(s);

    /// <summary>
    /// Whether an exact lookup takes two texts as the same. For XLOOKUP and XMATCH the order has them equal; é as one
    /// character and as e with an accent after it are the same to them, seen in Excel for Mac alone and so unsure. MATCH,
    /// VLOOKUP and HLOOKUP, and XLOOKUP and XMATCH with wildcards, tell those two apart, and do not take one character
    /// for two either: ß does not match ss there.
    /// </summary>
    public static bool SameForLookup(string a, string b, bool wildcards)
    {
        if (Order(a, b, out _) != 0)
        {
            if ((!wildcards || a.Length == b.Length) && JoinedOnWindows(a, b)) Value.Unsure++;
            return false;
        }
        if (string.Equals(a, b)) return true;
        if (HoldsPassedOver(a) || HoldsPassedOver(b)) Value.Unsure++;
        if (wildcards && !(a.Length == b.Length && (a.Length == 1 || Spelling(a) == Spelling(b)))) return false;
        if (ApartOnWindows(a, b) || (!wildcards && Spelling(a) != Spelling(b))) Value.Unsure++;
        return true;
    }

    /// <summary>How a text spells its accents: composed (C; text without an accent of its own too), decomposed (D) or mixed (M).</summary>
    static char Spelling(string s)
    {
        if (!HasMark(s)) return 'C';
        try { return s.IsNormalized(NormalizationForm.FormC) ? 'C' : s.IsNormalized(NormalizationForm.FormD) ? 'D' : 'M'; }
        catch (Exception e) when (e is ArgumentException or PlatformNotSupportedException) { return 'M'; }
    }

    /// <summary>Whether a text holds an accent as a character of its own (Unicode's marks).</summary>
    static bool HasMark(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            char ch = s[i];
            if (ch < '\u0300') continue;
            var category = char.IsHighSurrogate(ch) ? CharUnicodeInfo.GetUnicodeCategory(s, i) : CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) return true;
        }
        return false;
    }

    static string Normal(string s, NormalizationForm form)
    {
        // Text that is not Unicode (half of a pair alone) stays as it is, and so does all text without language data.
        try { return s.IsNormalized(form) ? s : s.Normalize(form); }
        catch (Exception e) when (e is ArgumentException or PlatformNotSupportedException) { return s; }
    }

    /// <summary>
    /// The key by which COUNTIF and its kin, UNIQUE, GROUPBY and PIVOTBY take two texts as the same: one for all the
    /// texts that the order has equal. Text that is equal to text of printable ASCII (a wide Ａ, x², a space that does
    /// not break) has that text in small letters for its key, and so has the plain text itself. The key of other text is
    /// the language data's own, after a mark that no plain text begins with.
    /// </summary>
    public static string SameKey(string s)
    {
        if (IsPlain(s)) return s.ToLowerInvariant();
        string spelt = Spelt(s);
        if (english == null) return Normal(spelt, NormalizationForm.FormC).ToLowerInvariant();
        if (InPlain(spelt) is { Length: > 0 } plain && ByLanguage(plain, spelt) == 0) return plain.ToLowerInvariant();
        return "\u0001" + Encoding.Latin1.GetString(english.GetSortKey(spelt, Options).KeyData);
    }

    /// <summary>The text of printable ASCII that a text might be equal to: each character as the plain one it is a form of. Null where there is none.</summary>
    static string? InPlain(string s)
    {
        s = Normal(s, NormalizationForm.FormKC);
        var text = new StringBuilder(s.Length);
        foreach (char c in s)
            if (PlaceOf(c) != 0) text.Append(c);
            else if (CharUnicodeInfo.GetDecimalDigitValue(c) is >= 0 and var digit) text.Append((char)('0' + digit));
            else if (!PassedOver(c)) return null;
        return text.ToString();
    }

    // The characters that are the same to a pattern and to SEARCH have one number, given when a character is first met.
    static readonly int[] classes = new int[char.MaxValue + 1];
    static readonly Dictionary<string, int> classOfKey = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether two characters are the same in a pattern (* and ?) and to SEARCH: where the order has them equal as texts of
    /// one character, so a wide Ａ is A and ² is 2. Half of a pair is the same as itself alone. <paramref name="onWindows"/>:
    /// as Excel for Windows has it, where µ and a space that does not break are the same as no other character.
    /// </summary>
    public static bool SameLetter(char a, char b, bool onWindows)
    {
        if (a == b) return true;
        if (a < 128 && b < 128) return char.ToUpperInvariant(a) == char.ToUpperInvariant(b);
        if (onWindows && (Separate(a) || Separate(b)))
            return Separate(a) && Separate(b) && char.ToUpperInvariant(a) == char.ToUpperInvariant(b);
        return !char.IsSurrogate(a) && !char.IsSurrogate(b) && ClassOf(a) == ClassOf(b);
    }

    static int ClassOf(char c)
    {
        int known = Volatile.Read(ref classes[c]);
        if (known != 0) return known;
        string key = SameKey(c.ToString());
        lock (classOfKey)
            if (!classOfKey.TryGetValue(key, out known)) classOfKey[key] = known = classOfKey.Count + 1;
        Volatile.Write(ref classes[c], known);
        return known;
    }

    /// <summary>Texts that COUNTIF and its kin take as the same, for tables of texts; text of ASCII is not copied.</summary>
    public static readonly IEqualityComparer<string> Criteria = new CriteriaComparer();

    sealed class CriteriaComparer : IEqualityComparer<string>
    {
        public bool Equals(string? a, string? b)
        {
            if (a == null || b == null) return (object?)a == b;
            return a.Equals(b, StringComparison.OrdinalIgnoreCase) || (!(IsPlain(a) && IsPlain(b)) && SameKey(a) == SameKey(b));
        }

        // The key of plain text is the text in small letters, so one number serves both kinds of text.
        public int GetHashCode(string s) => StringComparer.OrdinalIgnoreCase.GetHashCode(IsPlain(s) ? s : SameKey(s));
    }
}
