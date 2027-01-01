using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

public static partial class WorkbookIO {
    // A workbook need not have a part for its formats, and simple programs write one without it: all of its cells are in the General format. A date, a
    // percentage or a colour needs the part, so a workbook that is saved with changes gets a plain one, in a copy of the package (Windows 5.4.22 opens
    // such a workbook with plain formats). A cell that names a format in it keeps the General one.
    static string WithStyles(string source, string staging) {
        const string book = "xl/workbook.xml";
        using var zip = ZipFile.OpenRead(source);
        if (PartRelations(zip, book).Any(r => r.type.EndsWith("/styles", StringComparison.OrdinalIgnoreCase) && Entry(zip, r.part) != null)) return source;
        string part = Entry(zip, "xl/styles.xml") == null ? "xl/styles.xml" : "xl/statsdirectStyles.xml";     // one that nothing refers to stays as it is
        int named = 0;
        foreach (var (type, sheet) in PartRelations(zip, book).Where(r => r.type.EndsWith("/worksheet", StringComparison.OrdinalIgnoreCase))) {
            using var stream = Entry(zip, sheet)?.Open();
            if (stream == null) continue;
            using var reader = XmlReader.Create(stream);
            while (reader.Read())
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName is "c" or "row" or "col"
                    && int.TryParse(reader.GetAttribute(reader.LocalName == "col" ? "style" : "s"), NumberStyles.None, CultureInfo.InvariantCulture, out int id)) named = Math.Max(named, Math.Min(id, 65000));
        }
        var styles = new XDocument(new XElement(S + "styleSheet"));
        CompleteStyles(styles.Root, named + 1);
        styles.Root.Add(new XElement(S + "cellStyles", new XAttribute("count", 1), new XElement(S + "cellStyle", new XAttribute("name", "Normal"), new XAttribute("xfId", 0), new XAttribute("builtinId", 0))));
        var types = ReadXml(zip, "[Content_Types].xml");
        types.Root.Elements().Where(e => string.Equals((string)e.Attribute("PartName"), "/" + part, StringComparison.OrdinalIgnoreCase)).Remove();
        types.Root.Add(new XElement(types.Root.Name.Namespace + "Override", new XAttribute("PartName", "/" + part),
            new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml")));
        string relations = RelationsPart(book);
        var links = ReadXml(zip, relations);
        links.Root.Elements(PackageRel + "Relationship").Where(e => ((string)e.Attribute("Type") ?? "").EndsWith("/styles", StringComparison.OrdinalIgnoreCase)).Remove();
        links.Root.Add(new XElement(PackageRel + "Relationship", new XAttribute("Id", "StatsDirectStyles"),
            new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"), new XAttribute("Target", "/" + part)));
        var changed = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase) { ["[Content_Types].xml"] = types, [relations] = links, [part] = styles };
        var target = Path.Combine(staging, "styled.xlsx");
        using var output = new ZipArchive(File.Create(target), ZipArchiveMode.Create);
        foreach (var (name, document) in changed) { using var into = output.CreateEntry(name, CompressionLevel.Optimal).Open(); SavePart(document, into); }
        foreach (var item in zip.Entries.Where(e => !changed.ContainsKey(e.FullName))) {
            using var from = item.Open();
            using var into = output.CreateEntry(item.FullName, CompressionLevel.Optimal).Open();
            from.CopyTo(into);
        }
        return target;
    }
    // Adds the sections that a cell's format refers to and that this part does not have, each with its plain first entry.
    static void CompleteStyles(XElement root, int cells = 1) {
        string[] order = { "numFmts", "fonts", "fills", "borders", "cellStyleXfs", "cellXfs" };
        void Section(string name, params XElement[] first) {
            var section = root.Element(S + name);
            if (section == null) {
                section = new XElement(S + name);
                var before = root.Elements().LastOrDefault(e => Array.IndexOf(order, e.Name.LocalName) is int at && at >= 0 && at < Array.IndexOf(order, name));
                if (before == null) root.AddFirst(section); else before.AddAfterSelf(section);
            }
            if (section.HasElements) return;
            section.Add(first);
            section.SetAttributeValue("count", first.Length);
        }
        XElement Value(string name, object value) => new(S + name, new XAttribute("val", value));
        XElement Fill(string pattern) => new(S + "fill", new XElement(S + "patternFill", new XAttribute("patternType", pattern)));
        XElement Plain(params XAttribute[] more) => new(S + "xf", new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0), more);
        Section("fonts", new XElement(S + "font", Value("sz", 11), Value("name", "Calibri"), Value("family", 2)));
        Section("fills", Fill("none"), Fill("gray125"));
        Section("borders", new XElement(S + "border", new[] { "left", "right", "top", "bottom", "diagonal" }.Select(side => new XElement(S + side))));
        Section("cellStyleXfs", Plain());
        Section("cellXfs", Enumerable.Range(0, cells).Select(_ => Plain(new XAttribute("xfId", 0))).ToArray());
    }
    // The number format of a cell decides whether Excel and StatsDirect read its stored number as a number, a date or a
    // duration. A value that its cell's format would turn into something else takes a number format of its own kind, so that a
    // saved workbook opens with what the worksheet showed. The cell keeps its font, fill, borders and alignment.
    sealed class CellStyles {
        // The worksheet shows a number in this format as its date (Grid/worksheet-appearance.mjs, displayText), as Excel does.
        const string ShownDate = "yyyy-mm-dd";
        const int General = 0, DateTimeFormat = 22, DurationFormat = 46;   // Excel's own m/d/yy h:mm and [h]:mm:ss
        readonly string part;
        readonly XDocument document;
        readonly XElement parent;
        readonly List<XElement> items;
        readonly List<(NumberFormat format, bool shownDate)> formats = new();
        readonly Dictionary<int, string> codes = new();     // the workbook's own number formats
        readonly Dictionary<(int, int), string> variants = new();
        Dictionary<string, int> known;
        bool changed;

        CellStyles(string part, XDocument document) {
            this.part = part; this.document = document;
            CompleteStyles(document.Root);     // the first cell format is that of every cell that names none
            parent = document.Root.Element(S + "cellXfs");
            items = parent.Elements(S + "xf").ToList();
            foreach (var f in document.Root.Element(S + "numFmts")?.Elements(S + "numFmt") ?? Enumerable.Empty<XElement>())
                codes[(int)f.Attribute("numFmtId")] = (string)f.Attribute("formatCode") ?? "";
            foreach (var xf in items) {
                int id = (int?)xf.Attribute("numFmtId") ?? 0;
                string code = codes.GetValueOrDefault(id);
                formats.Add((ParseFormat(id, code), code == ShownDate));
            }
        }
        // Null for a workbook without a styles part, whose cells are all in the General format.
        public static CellStyles Open(ZipArchive zip) {
            var relation = ReadXml(zip, "xl/_rels/workbook.xml.rels").Root.Elements(PackageRel + "Relationship")
                .FirstOrDefault(e => ((string)e.Attribute("Type") ?? "").EndsWith("/styles", StringComparison.OrdinalIgnoreCase));
            string target = (string)relation?.Attribute("Target");
            var entry = target == null ? null : Entry(zip, ResolveTarget(target));
            return entry == null ? null : new CellStyles(entry.FullName, ReadXml(zip, entry.FullName));
        }
        public bool Is(ZipArchiveEntry entry) => string.Equals(entry.FullName, part, StringComparison.OrdinalIgnoreCase);
        // A worksheet can need a style that the workbook does not have, so this part is written after all of them.
        public void CopyTo(ZipArchive target, ZipArchive source) {
            using var into = target.CreateEntry(part, CompressionLevel.Optimal).Open();
            if (changed) { SavePart(document, into); return; }
            using var from = Entry(source, part).Open();
            from.CopyTo(into);
        }
        public void Update(Action<string, XDocument> write) { if (changed) write(part, document); }

        // The style for the i-th value of a column, which goes in a cell of the given style.
        public string For(string style, ColumnData data, int i, bool date1904) {
            byte kind = data.Kinds[i];
            if (kind == 1 || data.HasSerial(i)) return For(style, kind, data.Nums[i], date1904);
            if (kind == 3 && TryDateSerial(data.TextAt(i), date1904, out var serial)) return For(style, kind, serial, date1904);
            if (kind == 4 && TryDuration(data.TextAt(i), out var span) && !DurationBeyondLastDay(span.TotalDays, date1904))
                return For(style, kind, span.TotalDays, date1904);
            return style;
        }
        // The style for a number (kind 1), a date (3) or a duration (4) that is stored as this number.
        public string For(string style, byte kind, double value, bool date1904) {
            int at = Index(style);
            var (format, shownDate) = at < formats.Count ? formats[at] : default;
            byte shown = format?.KindFor(value) ?? FormatNumber;
            byte reads = shown != FormatNumber && TryDateTimeText(value, shown, date1904, out var read, out _) ? read : (byte)1;
            // Excel shows ######## for a negative number in a date format, so a number needs a format for numbers.
            if (kind == 1 ? shown == FormatNumber || shownDate && reads == 3 : reads == kind) return style;
            return Variant(at, kind == 3 ? DateTimeFormat : kind == 4 ? DurationFormat : General);
        }
        // The same look with the General number format.
        public string WithoutNumberFormat(string style) {
            int at = Index(style);
            return at >= items.Count || ((int?)items[at].Attribute("numFmtId") ?? 0) == General ? style : Variant(at, General);
        }
        // The same look with the number format of another style.
        public string WithNumberFormat(string style, string other) {
            int at = Index(style), format = Format(Index(other));
            return Format(at) == format ? style : Variant(at, format);
        }
        int Format(int at) => at < items.Count ? (int?)items[at].Attribute("numFmtId") ?? General : General;
        static XElement Plain() => new(S + "xf", new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0), new XAttribute("xfId", 0));
        static int Index(string style) => int.TryParse(style, NumberStyles.None, CultureInfo.InvariantCulture, out int at) ? at : 0;
        string Variant(int at, int format) {
            if (variants.TryGetValue((at, format), out var id)) return id;
            var xf = at < items.Count ? new XElement(items[at]) : Plain();
            xf.SetAttributeValue("numFmtId", format);
            xf.SetAttributeValue("applyNumberFormat", 1);
            if (known == null) {
                known = new();
                for (int i = 0; i < items.Count; i++) known.TryAdd(Key(items[i]), i);
            }
            if (!known.TryGetValue(Key(xf), out int index)) {
                index = items.Count;
                if (index >= 65490) throw new Exception("This workbook already contains too many distinct cell formats.");
                parent.Add(xf); items.Add(xf); known.Add(Key(xf), index);
                string code = codes.GetValueOrDefault(format);
                formats.Add((ParseFormat(format, code), code == ShownDate));
                parent.SetAttributeValue("count", items.Count);
                changed = true;
            }
            id = index.ToString(CultureInfo.InvariantCulture);
            variants.Add((at, format), id);
            return id;
        }
        // Two styles with the same key look the same. The flag says only that a cell departs from its named style.
        static string Key(XElement xf) => string.Join(" ", xf.Attributes().Where(a => a.Name != "applyNumberFormat" && !a.IsNamespaceDeclaration)
            .OrderBy(a => a.Name.ToString(), StringComparer.Ordinal).Select(a => a.ToString())) + string.Concat(xf.Elements().Select(e => e.ToString(SaveOptions.DisableFormatting)));
    }
}
