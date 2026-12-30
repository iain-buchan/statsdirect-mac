using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using FunctionTable = StatsDirect.Formulas.FunctionTable;

public static partial class WorkbookIO {
    // Excel accepts rather less in the file than the formula engine does on opening it.
    // Keep ordinary white space (including intersection) and quoted and structured names.
    // A non-blank token following a gap is handled on its own turn.
    // The names that the workbook defines are needed to tell one from a function handed over by its name.
    static string FileSpelling(string formula, out bool namesSheet, HashSet<string> defined = null) {
        namesSheet = false;
        formula = MarkLocalNames(formula, defined) ?? formula;
        StringBuilder result = null;
        int kept = 0;
        bool single = false;
        void Replace(int start, int end, string word) {
            (result ??= new StringBuilder(formula.Length + 16)).Append(formula, kept, start - kept).Append(word);
            kept = end;
        }
        int Next(int i) { while (i < formula.Length && char.IsWhiteSpace(formula[i])) i++; return i; }
        for (int i = 0, end; i < formula.Length; i = end) {
            char c = formula[i];
            if (c is '"' or '\'') { end = AfterQuotes(formula, i); continue; }
            if (c == '[') { end = AfterBrackets(formula, i); continue; }
            if (char.IsWhiteSpace(c)) {
                end = Next(i);
                if (end < formula.Length && formula[end] == '!') Replace(i, end, "");
                else if (formula.AsSpan(i, end - i).ContainsAnyExcept(" \r\n")) Replace(i, end, " ");
                continue;
            }
            if (c == '#' && i + 1 < formula.Length && char.IsAsciiLetter(formula[i+1])) {
                end = i + 1;
                while (end < formula.Length && (char.IsAsciiLetterOrDigit(formula[end]) || formula[end] is '/' or '_')) end++;
                if (end < formula.Length && formula[end] is '!' or '?') end++;
                // Some files keep the address after a deleted sheet. The reader takes the
                // entire token as #REF!, but Excel rejects the file if the address remains.
                if (formula.AsSpan(i, end - i).Equals("#REF!", StringComparison.OrdinalIgnoreCase)) {
                    int first = Next(end), last = AfterWord(formula, first);
                    if (last > first && ReadAddress(formula.AsSpan(first, last-first), out _, out int col, out _, out int row)) {
                        int colon = Next(last);
                        if (colon < formula.Length && formula[colon] == ':') {
                            int tail = Next(colon + 1), stop = AfterWord(formula, tail);
                            if (stop > tail && ReadAddress(formula.AsSpan(tail, stop-tail), out _, out int x, out _, out int y)
                                && (x == 0) == (col == 0) && (y == 0) == (row == 0)) {
                                Replace(end, stop, "");
                                end = stop;
                            }
                        } else if (row != 0 && col != 0) {
                            Replace(end, last, "");
                            end = last;
                        }
                    }
                }
                continue;
            }
            if (c == '!') namesSheet = true;
            if (c == '@') single = true;
            end = AfterWord(formula, i);
            if (end == i) { end++; continue; }
            int op = Next(end);
            if (op == formula.Length) continue;
            var word = formula.AsSpan(i, end - i);
            if (formula[op] == ':') {
                int start = Next(op + 1), stop = AfterWord(formula, start);
                // Some foreign files write $00000001. Strip the padding before checking
                // the worksheet limits (seven digits for a row). Do not touch a 3D name.
                int after = Next(stop);
                if (stop > start && (after == formula.Length || formula[after] != '!') &&
                    (op > end || start > op + 1 || word.Contains('0') || formula.AsSpan(start, stop - start).Contains('0'))) {
                    var right = formula.AsSpan(start, stop - start);
                    if (ShiftLines(LineWord(word), LineWord(right), 0, 0) != null) {
                        Replace(i, stop, string.Concat(LineWord(word), ":", LineWord(right)));
                        end = stop;
                    }
                }
            } else if (formula[op] == '!') {
                // Excel does not read TRUE!A1, though it does Q1!A1 and 2024!A1.
                if ((word[0] == '.' || word.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || word.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
                    && (i == 0 || formula[i-1] is not (']' or ':'))) Replace(i, end, string.Concat("'", word, "'"));
            } else if (formula[op] == '(') {
                const StringComparison same = StringComparison.OrdinalIgnoreCase;
                var name = word;
                while (name.StartsWith("_xlfn.", same) || name.StartsWith("_xlws.", same)) name = name[6..];
                string mark = name.Equals("SINGLE", same) || name.Equals("ANCHORARRAY", same) ? "_xlfn." :
                              FunctionTable.Find(name) is { } def ? FunctionTable.FileMark(def) : "";
                if (mark.Length != 0 && !word[..(word.Length - name.Length)].Equals(mark, same))
                    Replace(i, end - name.Length, mark);
            }
        }
        string text = result == null ? formula : result.Append(formula, kept, formula.Length - kept).ToString();
        return single ? ForParser(text, keepSpaces: true) : text;
    }

    // LET and LAMBDA have a mark before each name that they give as well. Excel removes _xlfn.LET(n,3,n*2) from the workbook and shows
    // #NAME? for LET(n,3,n*2), so all the marks are added, or none (null) where something in the formula is not certain. A function that
    // is handed over by its name has one too: Excel takes the SUM of _xlfn.BYROW(A1:B2,SUM) for a name. (None that the workbook or a
    // table of it has, <defined>: that is what stands there. BYROW and its kin take no function first.)
    static readonly string[] TakingFunctions = ["BYROW", "BYCOL", "MAP", "REDUCE", "SCAN", "MAKEARRAY", "GROUPBY", "PIVOTBY"];
    static readonly SearchValues<string> GivingNames = SearchValues.Create(["LET", "LAMBDA", ..TakingFunctions], StringComparison.OrdinalIgnoreCase);
    static string MarkLocalNames(string formula, HashSet<string> defined) {
        const StringComparison same = StringComparison.OrdinalIgnoreCase;
        if (!formula.AsSpan().ContainsAny(GivingNames)) return formula;
        StringBuilder result = null;
        int kept = 0;
        void Mark(int start, int end, string mark) {
            (result ??= new StringBuilder(formula.Length + 32)).Append(formula, kept, start - kept).Append(mark);
            kept = end;
        }
        var open = new Stack<LocalScope>();
        var names = new List<string>();   // those that can be used here
        string opens = null;
        char before = '\0';
        for (int i = 0, end; i < formula.Length; i = end) {
            char c = formula[i];
            end = i + 1;
            if (char.IsWhiteSpace(c)) continue;
            char previous = before;
            before = c;
            open.TryPeek(out var scope);
            bool first = scope is { First: true };
            if (first) scope.First = false;
            if (c is '"' or '\'') { end = AfterQuotes(formula, i); continue; }
            if (c == '[') {
                // A parameter that a call may leave out.
                if (first && scope.Function == "LAMBDA") return null;
                end = AfterBrackets(formula, i);
                continue;
            }
            if (c is '(' or '{') { open.Push(new LocalScope { Function = opens, Names = names.Count, First = true }); opens = null; continue; }
            if (c is ')' or '}') {
                if (scope == null) return null;
                names.RemoveRange(scope.Names, names.Count - scope.Names);
                open.Pop();
                continue;
            }
            if (c == ',' && scope != null) {
                scope.First = scope.Later = true;
                // A name of LET is known from the end of its value: the second comma after it.
                if (scope.Given != null && scope.InValue) { names.Add(scope.Given); scope.Given = null; }
                scope.InValue = scope.Given != null;
                continue;
            }
            if (c == '#') {
                while (end < formula.Length && (char.IsAsciiLetterOrDigit(formula[end]) || formula[end] is '/' or '_' or '!' or '?')) end++;
                continue;
            }
            end = AfterWord(formula, i);
            if (end == i) { end++; continue; }
            int next = end;
            while (next < formula.Length && char.IsWhiteSpace(formula[next])) next++;
            char after = next < formula.Length ? formula[next] : '\0';
            string word = formula[i..end], name = word;
            if (after == '(') {
                while (name.StartsWith("_xlfn.", same) || name.StartsWith("_xlws.", same)) name = name[6..];
                if (name.Equals("LET", same) || name.Equals("LAMBDA", same)) {
                    if (!word.Equals("_xlfn." + name, same)) Mark(i, end - name.Length, "_xlfn.");
                    opens = name.ToUpperInvariant();
                    continue;
                }
                if (Array.Exists(TakingFunctions, f => f.Equals(name, same))) opens = "takes a function";
                // A function's own name calls the function, also where a local name is the same.
                if (FunctionTable.Find(name) != null) continue;
            }
            bool optional = word.StartsWith("_xlop.", same), marked = optional || word.StartsWith("_xlpm.", same);
            if (marked) name = word[6..];
            if (first && after == ',' && (scope.Function == "LAMBDA" || scope.Function == "LET" && scope.Given == null)) {
                if (!MayBeLocal(name, scope.Function == "LAMBDA") || optional && scope.Function == "LET" ||
                    names.FindIndex(scope.Names, n => n.Equals(name, same)) >= 0) return null;
                if (!marked) Mark(i, i, "_xlpm.");
                if (scope.Function == "LET") scope.Given = name;
                else names.Add(name);
            } else if (!marked && previous != '!' && after != '!' && names.Exists(n => n.Equals(name, same))) {
                // A:B may be two columns, or all from the cell of one name to that of the other.
                if (previous == ':' || after == ':') return null;
                Mark(i, i, "_xlpm.");
            } else if (first && after is ',' or ')' && (scope.Function == "takes a function" && scope.Later || scope.Function == "LET" && scope.InValue) &&
                       defined?.Contains(word) == false && !IsTruthValue(word) && FunctionTable.Find(word) != null)
                Mark(i, i, "_xleta.");
        }
        return open.Count > 0 ? null : result == null ? formula : result.Append(formula, kept, formula.Length - kept).ToString();
    }

    sealed class LocalScope {
        public string Function, Given;   // LET, LAMBDA, a function that takes others, or none; the name whose value is being read
        public int Names;                // how many names could be used before it
        public bool First, Later, InValue;      // at the start of an argument; after the first argument; in the value of Given
    }

    // TRUE and FALSE are functions as well, but alone they are the values.
    static bool IsTruthValue(string word) => word.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || word.Equals("FALSE", StringComparison.OrdinalIgnoreCase);

    static bool MayBeLocal(string name, bool parameter) {
        if (name.Length == 0 || !(char.IsLetter(name[0]) || name[0] is '_' or '\\') || name.Contains('$') || parameter && name.Contains('.')) return false;
        if (IsTruthValue(name)) return false;
        return !(ReadAddress(name, out _, out int col, out _, out int row) && col != 0 && row != 0);
    }

    static ReadOnlySpan<char> LineWord(ReadOnlySpan<char> word) {
        int start = word[0] == '$' ? 1 : 0;
        if (start == word.Length || word[start] != '0') return word;
        var digits = word[start..].TrimStart('0');
        if (digits.IsEmpty || digits.ContainsAnyExceptInRange('0', '9')) return word;
        return start == 0 ? digits : string.Concat("$", digits);
    }

    // Only imported parts needing correction take this path. It runs on the staged file, after
    // edit and ownership checks, including on Save As when a sheet was copied byte for byte.
    // An edit moving references has already unshared the formulas. Otherwise use the original
    // master at its original address, even if a follower precedes it in the XML.
    internal sealed record MasterFormula(string Text, int Row, int Col);
    static void SpellWorkbook(string file, string temporary, CalculationInfo info) {
        if (!info.SpellNames && info.SpellSheets.Count == 0) return;
        using (var source = ZipFile.OpenRead(file))
        using (var output = ZipFile.Open(temporary, ZipArchiveMode.Create)) {
            foreach (var entry in source.Entries) {
                using var input = entry.Open();
                using var into = output.CreateEntry(entry.FullName, CompressionLevel.Optimal).Open();
                if (info.SpellNames && entry.FullName.Equals("xl/workbook.xml", StringComparison.OrdinalIgnoreCase)) {
                    var book = XDocument.Load(input, LoadOptions.PreserveWhitespace);
                    foreach (var name in book.Root.Elements(S+"definedNames").Elements(S+"definedName"))
                        name.Value = FileSpelling(name.Value, out _, info.DefinedNames);
                    using var writer = XmlWriter.Create(into, PartSettings());
                    book.Save(writer);
                } else if (info.SpellSheets.TryGetValue(entry.FullName, out var masters)) SpellSheet(input, into, masters, info.DefinedNames);
                else input.CopyTo(into);
            }
        }
        File.Move(temporary, file, true);
    }

    static void SpellSheet(Stream input, Stream output, Dictionary<string, MasterFormula> masters, HashSet<string> defined) {
        using var reader = XmlReader.Create(input);
        // Each formula is read as an element of its own, which would declare the worksheet's namespace again.
        var settings = PartSettings();
        settings.NamespaceHandling = NamespaceHandling.OmitDuplicates;
        using var writer = XmlWriter.Create(output, settings);
        int row = 0, col = 0;
        while (reader.Read()) {
            if (reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == MainNs) {
                if (reader.LocalName == "row") {
                    row = int.TryParse(reader.GetAttribute("r"), NumberStyles.None, CultureInfo.InvariantCulture, out int r) ? r : row + 1;
                    col = 0;
                } else if (reader.LocalName == "c") {
                    if (reader.GetAttribute("r") is string address) (row, col) = ParseAddress(address);
                    else col++;
                } else if (reader.LocalName == "f" && reader.Depth == 4) {
                    using var subtree = reader.ReadSubtree();
                    var f = XElement.Load(subtree, LoadOptions.PreserveWhitespace);
                    if ((string)f.Attribute("t") == "shared" && (string)f.Attribute("si") is string id &&
                        masters != null && masters.TryGetValue(id, out var master)) {
                        f.Value = ShiftFormula(master.Text, row - master.Row, col - master.Col);
                        f.Attribute("t").Remove(); f.Attribute("si").Remove(); f.Attribute("ref")?.Remove();
                    }
                    if (f.Value.Length > 0) f.Value = FileSpelling(f.Value, out _, defined);
                    f.WriteTo(writer);
                    continue;
                }
            }
            CopyNode(reader, writer);
        }
    }
}
