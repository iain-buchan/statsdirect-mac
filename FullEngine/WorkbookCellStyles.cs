using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

public static partial class WorkbookIO {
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
        readonly Dictionary<(int, int), string> variants = new();
        Dictionary<string, int> known;
        bool changed;

        CellStyles(string part, XDocument document) {
            this.part = part; this.document = document;
            parent = document.Root.Element(S + "cellXfs");
            if (parent == null) {
                parent = new XElement(S + "cellXfs");
                var before = document.Root.Elements().LastOrDefault(e => e.Name.LocalName is "numFmts" or "fonts" or "fills" or "borders" or "cellStyleXfs");
                if (before == null) document.Root.AddFirst(parent); else before.AddAfterSelf(parent);
            }
            if (!parent.Elements(S + "xf").Any()) parent.Add(Plain());     // the style of every cell that names none
            items = parent.Elements(S + "xf").ToList();
            var codes = new Dictionary<int, string>();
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
            if (kind == 1) return For(style, kind, data.Nums[i], date1904);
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
                formats.Add((ParseFormat(format, null), false));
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
