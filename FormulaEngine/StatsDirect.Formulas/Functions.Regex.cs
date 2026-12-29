#nullable enable
using System;
using System.Text;

namespace StatsDirect.Formulas;

/// <summary>
/// REGEXTEST, REGEXEXTRACT and REGEXREPLACE, and the search by a pattern of XLOOKUP and XMATCH (match mode 3).
/// ExcelPattern reads the patterns. None of these is on the checked list: their results are for viewing only until Excel has been seen.
/// </summary>
static partial class FunctionTable
{
    static void RegisterRegex()
    {
        // Their numbers are cut off, 1.9999999 to 1, where most functions of texts take it for 2.
        Reg("REGEXTEST", 2, 3, Patterned(Each(v =>
        {
            if (!ToText(v[0], out string s, out var e) || !ToText(v[1], out string pattern, out e)) return e;
            double caseless = 0;
            if (v.Length > 2 && !ToNum(v[2], out caseless, out e)) return e;
            var re = PatternOf(pattern, Math.Truncate(caseless), s, out var early);
            if (re == null) return early;
            return re.Test(s) is { } found ? Value.Bool(found) : NotCalculatedHere;
        })));

        // The whole match (0, the default), every match in a row (1), or the groups of the first match in a row (2; the
        // text #N/A for a group that took no part).
        // Given several texts it answers for each, a row by its first value.
        Reg("REGEXEXTRACT", 2, 4, Patterned(EachOf((v, _) =>
        {
            if (!ToText(v[0], out string s, out var e) || !ToText(v[1], out string pattern, out e)) return e;
            double mode = 0, caseless = 0;
            if (v.Length > 2 && !ToNum(v[2], out mode, out e)) return e;
            if (v.Length > 3 && !ToNum(v[3], out caseless, out e)) return e;
            mode = Math.Truncate(mode);
            if (mode != 0 && mode != 1 && mode != 2) return VALUE;
            var re = PatternOf(pattern, Math.Truncate(caseless), s, out var early);
            if (re == null) return early;
            if (mode == 2 && re.Groups == 0) return VALUE;
            if (mode == 1)
            {
                var all = re.All(s);
                if (all == null) return NotCalculatedHere;
                return RowOfTexts(all.Count, k => Span(s, all[k], 0));
            }
            var m = re.Exec(s, 0);
            if (m == null) return NotCalculatedHere;
            if (m.Length == 0) return NA;
            return mode == 0 ? Value.Str(Span(s, m, 0)) : RowOfTexts(re.Groups, g => m[2 * g + 2] < 0 ? "#N/A" : Span(s, m, g + 1));
        }, firstOfMany: true)));

        // Every match replaced (0, the default), the nth, or with a negative number the nth from the end.
        Reg("REGEXREPLACE", 3, 5, Patterned(Each(v =>
        {
            if (!ToText(v[0], out string s, out var e) || !ToText(v[1], out string pattern, out e) || !ToText(v[2], out string with, out e)) return e;
            double occurrence = 0, caseless = 0;
            if (v.Length > 3 && !ToNum(v[3], out occurrence, out e)) return e;
            if (v.Length > 4 && !ToNum(v[4], out caseless, out e)) return e;
            occurrence = Math.Truncate(occurrence);
            var re = PatternOf(pattern, Math.Truncate(caseless), s, out var early);
            if (re == null) return early;
            var all = re.All(s);
            if (all == null) return NotCalculatedHere;
            int from = 0, to = all.Count;
            if (occurrence != 0)
            {
                double k = occurrence > 0 ? occurrence - 1 : all.Count + occurrence;
                if (k >= 0 && k < all.Count) { from = (int)k; to = from + 1; }
                else to = 0;
            }
            var text = new StringBuilder();
            int at = 0;
            for (int k = from; k < to; k++)
            {
                var m = all[k];
                text.Append(s, at, m[0] - at);
                if (!Replaced(text, with, s, m, re)) return VALUE;
                at = m[1];
                if (text.Length > 32767) return VALUE;
            }
            text.Append(s, at, s.Length - at);
            return text.Length > 32767 ? VALUE : Value.Str(text.ToString());
        })));
        // Every argument of these two is one value, and so is the answer.
        ofSingleValues.Add(table["REGEXTEST"].Call);
        ofSingleValues.Add(table["REGEXREPLACE"].Call);
    }

    /// <summary>
    /// Puts on the workbook's list why a pattern was not read or a search not made. The functions inside say so through
    /// ExcelPattern.Refused, since a function of single values is not handed the workbook.
    /// </summary>
    static Fn Patterned(Fn inner) => (ctx, call) =>
    {
        string? before = ExcelPattern.Refused;
        ExcelPattern.Refused = null;
        Value result = inner(ctx, call);
        if (ExcelPattern.Refused is { } why) ctx.Decline(why);
        ExcelPattern.Refused = before;
        return result;
    };

    /// <summary>
    /// The pattern, with capitals disregarded for 1. Null with #VALUE! for a case sensitivity other than 0 and 1, and
    /// with "not calculated" for a pattern or a text that is not read here.
    /// </summary>
    static ExcelPattern? PatternOf(string pattern, double caseless, string subject, out Value early)
    {
        early = VALUE;
        if (caseless != 0 && caseless != 1) return null;
        early = NotCalculatedHere;
        if (!ExcelPattern.Narrow(subject)) { ExcelPattern.Refused = ExcelPattern.Wide; return null; }
        var re = ExcelPattern.Of(caseless == 1 ? "(?i)" + pattern : pattern);
        if (re == null) ExcelPattern.Refused = ExcelPattern.Beyond;
        return re;
    }

    /// <summary>The text of a group of a match (0 the whole match), empty for a group that took no part.</summary>
    static string Span(string s, int[] m, int g) => m[2 * g] < 0 ? "" : s[m[2 * g]..m[2 * g + 1]];

    /// <summary>A row of texts, or #N/A for none.</summary>
    static Value RowOfTexts(int count, Func<int, string> text)
    {
        if (count == 0) return NA;
        var row = new ArrayValue(1, count);
        for (int k = 0; k < count; k++) row.Set(k, Value.Str(text(k)));
        row.DetectNumbers();
        return Value.Arr(row);
    }

    /// <summary>
    /// A replacement for one match: $n and ${n} its groups, $name and ${name} those with a name, $$ a dollar. False for
    /// any other $ and for a group that is not there: #VALUE!.
    /// </summary>
    static bool Replaced(StringBuilder to, string with, string s, int[] m, ExcelPattern re)
    {
        for (int i = 0; i < with.Length; i++)
        {
            char c = with[i];
            if (c != '$') { to.Append(c); continue; }
            if (++i >= with.Length) return false;
            if (with[i] == '$') { to.Append('$'); continue; }
            bool braced = with[i] == '{';
            int from = braced ? i + 1 : i, end = from;
            bool number = from < with.Length && char.IsAsciiDigit(with[from]);
            while (end < with.Length && (number ? char.IsAsciiDigit(with[end]) : char.IsLetterOrDigit(with[end]) || with[end] == '_')) end++;
            if (end == from || (braced && (end >= with.Length || with[end] != '}'))) return false;
            int group;
            if (number) { if (!int.TryParse(with.AsSpan(from, end - from), System.Globalization.CultureInfo.InvariantCulture, out group)) return false; }
            else if (!re.Names.TryGetValue(with[from..end], out group)) return false;
            if (group > re.Groups) return false;
            to.Append(Span(s, m, group));
            i = braced ? end : end - 1;
        }
        return true;
    }

    /// <summary>
    /// Match mode 3 of XLOOKUP and XMATCH: the place of the first text in which the pattern is found, from the end with
    /// search mode -1. The key and the values are read as text (42 finds 42, an empty cell is empty text, past the
    /// occupied part of a column too). A search by halving is #VALUE!. For viewing only.
    /// </summary>
    static int PatternPlace(EvalContext ctx, in Vector vector, int size, in Value key, double searchMode, out Value error)
    {
        error = default;
        if (Math.Abs(searchMode) == 2) { error = VALUE; return -1; }
        ctx.TaintedByFunction = true;
        var re = ExcelPattern.Of(key.IsEmpty ? "" : key.ToString());
        if (re == null) { error = ctx.Decline(ExcelPattern.Beyond); return -1; }
        string? before = ExcelPattern.Refused;
        ExcelPattern.Refused = null;
        int place = Search(re, vector, size, searchMode);
        if (ExcelPattern.Refused is { } why) { error = ctx.Decline(why); place = -1; }
        ExcelPattern.Refused = before;
        return place;

        static int Search(ExcelPattern re, in Vector vector, int size, double searchMode)
        {
            int n = vector.Length;
            if (re.Test("") is not { } blanks) return -1;
            if (blanks && searchMode < 0 && size > n) return size - 1;
            for (int j = 0; j < n; j++)
            {
                int i = searchMode > 0 ? j : n - 1 - j;
                Value v = vector[i];
                if (v.IsError) continue;
                string text = v.IsEmpty ? "" : v.ToString();
                if (!ExcelPattern.Narrow(text)) { ExcelPattern.Refused = ExcelPattern.Wide; return -1; }
                if (re.Test(text) is not { } hit) return -1;
                if (hit) return i;
            }
            return blanks && searchMode > 0 && size > n ? n : -1;
        }
    }
}
