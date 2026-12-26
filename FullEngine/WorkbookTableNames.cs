using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ClosedXML.Parser;

public static partial class WorkbookIO {
    // Excel writes an apostrophe before each [ ] # and ' in the heading of a table column that a formula names: Trial[Dose '[mg']]. Mac
    // versions until 1.3.1 left them out whenever a change moved cells, and cut a heading in two at a colon: Trial[[Time (hh]:[mm)]]. They
    // also lost the exclamation mark before a table of another workbook: [1]!Other[Dose]. Excel opens such a file only after a repair,
    // which puts the last result in the place of the formula, or reads the formula as #REF!. Until then the headings of the table tell
    // what was meant. A workbook is put right as it opens, in the private copy that the worksheet and every save are made from. What a cut
    // heading stood for cannot be told from a run of columns, so the user hears of it.
    static readonly char[] Marked = { '[', ']', '#', '\'' };
    static readonly string[] TableWords = { "#All", "#Data", "#Headers", "#Totals", "#This Row" };

    // What the user is told about it, and what of that still holds once the workbook is saved. Null when there is nothing to tell.
    static (string now, string saved) MendTableNames(string copy) {
        string mended = copy + ".mended";
        try {
            var cut = new List<string>();
            using (var zip = ZipFile.OpenRead(copy)) {
                var sheets = new Package(zip, true).Sheets.ToDictionary(s => s.Entry, s => s.Name, StringComparer.OrdinalIgnoreCase);
                var parts = sheets.Keys.SelectMany(s => PartRelations(zip, s)).Where(r => r.type.EndsWith("/table")).Select(r => r.part).ToList();
                var tables = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var table in parts.Select(p => ReadXml(zip, p).Root))
                    tables[(string)table.Attribute("displayName") ?? (string)table.Attribute("name") ?? ""] =
                        table.Descendants(S + "tableColumn").Select(c => Unescape((string)c.Attribute("name") ?? "")).OrderByDescending(h => h.Length).ToList();
                if (!tables.Values.Any(headings => headings.Any(h => h.Contains(':') || h.IndexOfAny(Marked) >= 0)) &&
                    !zip.Entries.Any(e => e.FullName.StartsWith("xl/externalLinks/", StringComparison.OrdinalIgnoreCase))) return default;

                var replaced = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
                foreach (var part in parts.Prepend("xl/workbook.xml")) {
                    var document = ReadXml(zip, part);
                    foreach (var formula in document.Descendants().Where(e => e.Name.Namespace == S && e.Name.LocalName is "definedName" or "calculatedColumnFormula" or "totalsRowFormula")) {
                        if (WithTableNames(formula.Value, tables, out bool isCut) is string right) {
                            formula.Value = right;
                            replaced[part] = document;
                        } else if (isCut && formula.Name.LocalName == "definedName") cut.Add("the name " + (string)formula.Attribute("name"));
                    }
                }
                var wrong = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (sheet, name) in sheets)
                    foreach (var (cell, formula) in Formulas(Entry(zip, sheet)))
                        if (WithTableNames(formula, tables, out bool isCut) != null) wrong.Add(sheet);
                        else if (isCut) cut.Add(cell == null ? name : name + "!" + cell);

                if (replaced.Count + wrong.Count > 0) {
                    using var file = OperatingSystem.IsWindows() ? File.Create(mended)
                        : new FileStream(mended, new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, UnixCreateMode = File.GetUnixFileMode(copy) });
                    using var output = new ZipArchive(file, ZipArchiveMode.Create);
                    foreach (var entry in zip.Entries) {
                        using var into = output.CreateEntry(entry.FullName, CompressionLevel.Optimal).Open();
                        if (replaced.TryGetValue(entry.FullName, out var document)) { SavePart(document, into); continue; }
                        using var from = entry.Open();
                        if (wrong.Contains(entry.FullName)) MendSheet(from, into, tables); else from.CopyTo(into);
                    }
                }
            }
            bool changed = File.Exists(mended);
            if (changed) File.Move(mended, copy, true);
            string places = string.Join(", ", cut.Take(5)) + (cut.Count > 5 ? $" and {cut.Count - 5:N0} more" : "");
            string those = cut.Count == 1 ? "that formula" : "those formulas";
            string left = cut.Count == 0 ? "" : $"An earlier version of StatsDirect saved the {(cut.Count == 1 ? "formula" : "formulas")} in {places} in a form that Excel cannot read. Enter {those} again in Excel.";
            if (!changed) return left == "" ? default : (left, left);
            return ("An earlier version of StatsDirect saved formulas in this workbook in a form that Excel cannot read. They are corrected here" +
                (left == "" ? ". Save the workbook to keep the correction." : $", except in {places}. Save the workbook to keep the correction, and enter {those} again in Excel."), left);
        } catch (Exception) {   // the workbook opens as it is, or the reader says what is wrong with it
            try { File.Delete(mended); } catch { }
            return default;
        }
    }
    static IEnumerable<(string cell, string formula)> Formulas(ZipArchiveEntry sheet) {
        using var stream = sheet.Open();
        using var reader = XmlReader.Create(stream);
        string cell = null;
        bool more = reader.Read();
        while (more) {
            bool main = reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == MainNs;
            if (main && reader.LocalName == "c") cell = reader.GetAttribute("r");
            if (main && reader.LocalName == "f") {
                yield return (cell, reader.ReadElementContentAsString());
                more = !reader.EOF;
            } else more = reader.Read();
        }
    }
    static void MendSheet(Stream input, Stream output, Dictionary<string, List<string>> tables) {
        using var reader = XmlReader.Create(input, new XmlReaderSettings { IgnoreWhitespace = false });
        using var writer = XmlWriter.Create(output, PartSettings());
        bool more = reader.Read();
        while (more) {
            if (reader.NodeType == XmlNodeType.Element) {
                bool formula = reader.LocalName == "f" && reader.NamespaceURI == MainNs;
                writer.WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                writer.WriteAttributes(reader, true);
                if (formula) {
                    string text = reader.ReadElementContentAsString();
                    if (text != "") writer.WriteString(WithTableNames(text, tables, out _) ?? text);
                    writer.WriteEndElement();
                    more = !reader.EOF;
                    continue;
                }
                if (reader.IsEmptyElement) writer.WriteEndElement();
            } else if (reader.NodeType == XmlNodeType.EndElement) writer.WriteFullEndElement();
            else if (reader.NodeType == XmlNodeType.XmlDeclaration) writer.WriteStartDocument();
            else { writer.WriteNode(reader, true); more = !reader.EOF; continue; }
            more = reader.Read();
        }
    }

    // The formula with the apostrophes that Excel needs. Null when it has them all, and when it cannot be read. The headings come longest
    // first. cut: it has what the earlier versions left of a heading with a colon, or may have it.
    static string WithTableNames(string formula, Dictionary<string, List<string>> tables, out bool cut) {
        cut = false;
        if (!formula.Contains('[') || Rewritten(formula, tables, false, out _) != null) return null;
        try {
            string right = Rewritten(formula, tables, true, out cut);
            if (right != null) FormulaConverter.ModifyA1(right, "", 1, 1, new Relocation(0, 0));
            return right;
        } catch (Exception) { cut = true; return null; }              // it is no formula with them either
    }
    static string Rewritten(string formula, Dictionary<string, List<string>> tables, bool bare, out bool cut) {
        cut = false;
        var text = new StringBuilder();
        bool doubtful = false;
        int at = 0;
        while (at < formula.Length) {
            int start = at;
            char c = formula[at++];
            if (c is '"' or '\'') {                                   // a text, or the name of a worksheet
                while (at < formula.Length && formula[at] != c) at++;
                if (at++ >= formula.Length) { cut = true; return null; }
            } else if (InName(c)) {
                while (at < formula.Length && InName(formula[at])) at++;
                if (at < formula.Length && formula[at] == '[') {
                    // The headings of another workbook are not known here. A single one without signs is right as it stands.
                    char before = start > 0 ? formula[start - 1] : ' ';
                    bool other = before == ']';
                    List<string> headings = null;
                    if (before == '!' || other && !bare || !other && !tables.TryGetValue(formula[start..at], out headings)) return null;
                    at++;
                    var read = ReadColumns(formula, at, headings, bare && !other, out bool perhaps);
                    if (other) perhaps = read == null || read.Headings.Count > 1 || read.Text.Contains('\'') || formula[at] == '[' && formula[at + 1] != '#';
                    if (read == null) { cut = perhaps; return null; }
                    doubtful |= perhaps;
                    if (other) text.Append('!');
                    text.Append(formula, start, at - start).Append(read.Text);
                    at = read.End;
                    continue;
                }
            }
            text.Append(formula, start, at - start);
        }
        cut = doubtful;
        return bare && cut ? null : text.ToString();
    }
    static bool InName(char c) => char.IsLetterOrDigit(c) || c is '_' or '.' or '\\' or '?';
    static int Blanks(string f, int at) { while (at < f.Length && char.IsWhiteSpace(f[at])) at++; return at; }

    // What stands behind Trial[ up to its closing bracket, such as [#This Row],[Dose], and the headings that it names: read as Excel reads
    // it or, when bare, with the headings as they stand in the table. Null when it cannot be read. Without headings any name will do.
    sealed record ColumnNames(int End, string Text, List<string> Headings);
    static ColumnNames ReadColumns(string f, int at, List<string> headings, bool bare, out bool cut) {
        cut = false;
        if (at < f.Length && f[at] == ']') return new(at + 1, "]", new());
        int p = Blanks(f, at);
        if (p == f.Length) return null;
        if (f[p] != '[' || bare && ReadColumn(f, at, headings, true) != null) {
            var one = ReadColumn(f, at, headings, bare);
            cut = one != null ? IsEnd(one.Headings, headings) : IsCut(f, at, headings);
            return one;
        }
        var text = new StringBuilder(f[at..p]);
        var names = new List<string>();
        for (int run = 0; p < f.Length && f[p] == '[';) {             // [#This Row],[Dose] or [Dose]:[Double]
            int start = p + 1;
            cut |= IsCut(f, start, headings) || run > 0 && IsCut(f, run, headings);
            if (ReadColumn(f, start, headings, bare) is not { } column) return null;
            p = Blanks(f, column.End);
            if (p == f.Length || f[p] is not (']' or ',' or ':')) return null;
            run = f[p] == ':' ? start : 0;
            int next = f[p] == ']' ? p + 1 : Blanks(f, p + 1);
            text.Append('[').Append(column.Text).Append(f, column.End, next - column.End);
            names.AddRange(column.Headings);
            if (f[p] == ']') { cut |= IsEnd(names, headings); return new(next, text.ToString(), names); }
            p = next;
        }
        return null;
    }
    static bool Stands(string name, string f, int at) => at + name.Length <= f.Length && string.Compare(f, at, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) == 0;
    static ColumnNames ReadColumn(string f, int at, List<string> headings, bool bare) {
        foreach (string word in TableWords)
            if (Stands(word + "]", f, at)) return new(at + word.Length + 1, f.Substring(at, word.Length + 1), new());
        if (bare) {
            if (headings.FirstOrDefault(h => h != "" && Stands(h + "]", f, at)) is not string heading) return null;
            return new(at + heading.Length + 1, string.Concat(f.Substring(at, heading.Length).Select(c => Marked.Contains(c) ? "'" + c : c.ToString())) + "]", new() { heading });
        }
        var plain = new StringBuilder();
        for (int i = at; i < f.Length; i++) {
            if (f[i] == ']') return headings?.Contains(plain.ToString(), StringComparer.OrdinalIgnoreCase) != false ? new(i + 1, f[at..(i + 1)], new() { plain.ToString() }) : null;
            if (f[i] is '[' or '#' || f[i] == '\'' && (++i == f.Length || f[i] != '@' && !Marked.Contains(f[i]))) return null;
            plain.Append(f[i]);
        }
        return null;
    }
    // The earlier versions wrote [Time (hh]:[mm)] for [Time (hh:mm)], also when that was the first column of a run, whose last one is lost;
    // [Dose]:[Time (hh] for [Dose]:[Time (hh:mm)]; only [Dose] for [Dose]:[Dose: day 2]; and [1] for [1:1].
    static bool IsCut(string f, int at, List<string> headings) => headings != null && headings.Where(h => h.Contains(':')).Select(h => h.Split(':')).Any(part =>
        Stands(part[0] + "]:[" + part[1] + "]", f, at) || part[0] == part[1] && Stands(part[0] + "]", f, at) || headings.Any(h => Stands(h + "]:[" + part[0] + "]", f, at)));
    static bool IsEnd(List<string> names, List<string> headings) => headings != null && names.Count == 1 && headings.Any(h => h.StartsWith(names[0] + ":", StringComparison.OrdinalIgnoreCase));
}
