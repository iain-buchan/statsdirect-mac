using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

public static partial class WorkbookIO {
    // An omitted field leaves the original setting alone. An empty interval list
    // explicitly reveals all rows and columns. No worksheet values travel here.
    public sealed record HyperlinkMove(int FromCol, int FromRow, int ToCol, int ToRow);
    public sealed record WorksheetEdit(string Name, string SourceName, List<HiddenSpan> HiddenSpans = null, bool? Locked = null, List<Shift> Shifts = null,
        Freeze Freeze = null, List<ColumnWidth> Widths = null, ViewSettings Settings = null, List<CellStyle> Styles = null, List<CellNote> Comments = null, PageSettings PageSetup = null,
        bool FilterChanged = false, SheetFilter AutoFilter = null, List<HyperlinkMove> HyperlinkMoves = null) {
        internal bool LayoutChanged => Locked != null || Formatting;
        internal bool Formatting => HyperlinkMoves?.Count > 0 || FilterChanged || PageSetup != null || HiddenSpans != null || Freeze != null || Widths?.Count > 0 || Settings != null || Styles?.Count > 0 || Comments?.Count > 0;
    }

    static void CheckWorksheetLocks(Dictionary<string, bool> locks, List<SheetData> sheets,
                                    List<WorksheetEdit> settings, List<SheetInserts> inserts) {
        if (settings != null && locks.Keys.Any(key => settings.All(e => e.SourceName != key)))
            throw new Exception("A protected worksheet cannot be deleted. Unlock it in Excel first.");
        for (int i = 0; i < sheets.Count; i++) {
            var edit = settings?[i];
            string name = edit?.SourceName ?? sheets[i].Name;
            if (!locks.TryGetValue(name, out bool password)) continue;
            if (edit?.Locked != null && !password) continue;
            // Legacy result insertion has its own sheetProtection.insertColumns guard.
            // Only permit values going into those freshly inserted columns.
            var insertion = inserts.FirstOrDefault(s => s.Name == sheets[i].Name);
            if (edit == null && insertion != null && sheets[i].Columns.Keys.All(c => IsInserted(c, insertion.Inserts))) continue;
            if (edit != null && edit.Name != name || edit?.Formatting == true || edit?.Shifts?.Count > 0 ||
                edit?.Locked == false || sheets[i].Columns.Values.Any(c => c.Rows.Count > 0) ||
                inserts.Any(s => s.Name == sheets[i].Name))
                throw new Exception($"Worksheet '{name}' is protected. Unlock it before making changes.");
        }
        static bool IsInserted(int col, List<Insert> inserts) {
            for (int i = inserts.Count - 1; i >= 0; i--) {
                if (col < inserts[i].Col) continue;
                col -= inserts[i].Count;
                if (col < inserts[i].Col) return true;
            }
            return false;
        }
    }

    // Work only inside the save's private staging directory. Preserve parts the grid
    // doesn't interpret, including comments, styles and filters, and stream sheetData.
    static void WriteWorksheetLayouts(string path, string target, List<WorksheetEdit> edits) {
        using var source = ZipFile.OpenRead(path);
        var package = new Package(source, true);
        if (package.Sheets.Count != edits.Count) throw new Exception("The list of worksheets changed before saving.");
        var parts = package.Sheets.Select((s, i) => (s.Entry, edit: edits[i]))
            .Where(p => p.edit.LayoutChanged).ToDictionary(p => p.Entry, p => p.edit, StringComparer.OrdinalIgnoreCase);
        var changes = new Dictionary<string,XDocument>(StringComparer.OrdinalIgnoreCase);
        var legacy = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        StyleWriter styles = null;
        if (edits.Any(e => e.Styles?.Count > 0 || e.Settings?.FontName != null || e.Settings?.FontSize != null)) {
            var pathToStyles = PartRelations(source, "xl/workbook.xml").FirstOrDefault(r => r.type.EndsWith("/styles")).part;
            if (pathToStyles == null) throw new Exception("This workbook has no styles part. Save it in Excel before editing formats.");
            var doc = ReadXml(source, pathToStyles);
            styles = new StyleWriter(doc, edits);
            changes[pathToStyles] = doc;
        }
        foreach (var (part, edit) in parts) if (edit.Comments?.Count > 0)
            legacy[part] = EditNotes(source, changes, part, edit.Comments);
        if (edits.Any(e => e.FilterChanged)) changes["xl/workbook.xml"] = NameFilters(ReadXml(source, "xl/workbook.xml"), edits);
        using var output = new ZipArchive(File.Create(target), ZipArchiveMode.Create);
        foreach (var item in source.Entries) {
            if (changes.ContainsKey(item.FullName)) continue;
            using var from = item.Open();
            using var into = output.CreateEntry(item.FullName, CompressionLevel.Optimal).Open();
            if (parts.TryGetValue(item.FullName, out var edit)) WriteLayout(from, into, edit, styles, legacy.GetValueOrDefault(item.FullName));
            else from.CopyTo(into);
        }
        foreach (var (part, doc) in changes) {
            using var stream = output.CreateEntry(part, CompressionLevel.Optimal).Open();
            using var xml = XmlWriter.Create(stream, PartSettings());
            doc.Save(xml);
        }
    }

    // Excel keeps the range of a worksheet's filter in a hidden name as well, which belongs to that worksheet.
    static XDocument NameFilters(XDocument book, List<WorksheetEdit> edits) {
        const string FilterName = "_xlnm._FilterDatabase";
        var tabs = book.Root.Element(S + "sheets").Elements(S + "sheet").Select(e => (string)e.Attribute("name")).ToList();
        var names = book.Root.Element(S + "definedNames");
        foreach (var edit in edits.Where(e => e.FilterChanged)) {
            int index = tabs.IndexOf(edit.Name);
            names?.Elements(S + "definedName").Where(n => (string)n.Attribute("name") == FilterName && (int?)n.Attribute("localSheetId") == index).Remove();
            if (edit.AutoFilter?.Range is not FilterRange r) continue;
            if (names == null) {
                names = new XElement(S + "definedNames");
                // The schema puts them after the worksheets, function groups and links to other workbooks.
                book.Root.Elements().Last(e => e.Name.LocalName is "sheets" or "functionGroups" or "externalReferences").AddAfterSelf(names);
            }
            names.Add(new XElement(S + "definedName", new XAttribute("name", FilterName), new XAttribute("localSheetId", index), new XAttribute("hidden", 1),
                $"'{edit.Name.Replace("'", "''")}'!${ColumnName(r.X + 1)}${r.Y + 1}:${ColumnName(r.X + r.Width)}${r.Y + r.Height}"));
        }
        if (names?.HasElements == false) names.Remove();
        return book;
    }

    // A sparse, ordered list of non-overlapping intervals. Excel writes only visible
    // rows when zeroHeight is set, which makes hiding the unused tail cheap.
    static List<HiddenSpan> Intervals(List<HiddenSpan> spans, bool columns) {
        var result = new List<HiddenSpan>();
        foreach (var span in spans.Where(s => s.Columns == columns).OrderBy(s => s.First)) {
            if (span.First < 0 || span.Last < span.First || span.Last >= (columns ? MaxCols : MaxRows))
                throw new Exception("Invalid worksheet visibility range.");
            if (result.Count > 0 && result[^1].Last + 1 >= span.First)
                result[^1] = result[^1] with { Last = Math.Max(result[^1].Last, span.Last) };
            else result.Add(span);
        }
        return result;
    }

    // Split existing column definitions at visibility boundaries. A newly visible
    // zero-width column takes the normal width, not an invisible custom width.
    static void WriteLayoutColumns(XmlWriter writer, XElement cols, List<HiddenSpan> hidden, List<ColumnWidth> widths) {
        var styles = new XElement[MaxCols];
        foreach (var col in cols.Elements(S + "col")) {
            int first = (int?)col.Attribute("min") ?? 0, last = (int?)col.Attribute("max") ?? 0;
            if (first < 1 || last < first || last > MaxCols)
                throw new Exception("Invalid column formatting range. Correct it in Excel first.");
            for (int c = first - 1; c < last; c++) {
                if (styles[c] != null) throw new Exception("Overlapping column formats. Correct them in Excel first.");
                styles[c] = col;
            }
        }
        bool[] hide = new bool[MaxCols];
        if (hidden != null) foreach (var span in hidden) Array.Fill(hide, true, span.First, span.Last - span.First + 1);
        else for (int c = 0; c < MaxCols; c++)
            hide[c] = styles[c] != null && (XmlFlag(styles[c], "hidden") || (double?)styles[c].Attribute("width") == 0);
        foreach (var item in widths ?? new()) {
            if (item.Col < 0 || item.Col >= MaxCols || !(item.Width > 0 && item.Width <= 255)) throw new Exception("Invalid column width.");
            var original = styles[item.Col];
            var col = original == null ? new XElement(S+"col") : new XElement(original);
            col.SetAttributeValue("width", item.Width); col.SetAttributeValue("customWidth", 1);
            styles[item.Col] = col;
        }
        cols.Elements(S + "col").Remove();
        for (int first = 0, next; first < MaxCols; first = next) {
            next = first + 1;
            while (next < MaxCols && styles[next] == styles[first] && hide[next] == hide[first]) next++;
            if (styles[first] == null && !hide[first]) continue;
            var col = styles[first] == null ? new XElement(S + "col") : new XElement(styles[first]);
            col.SetAttributeValue("min", first + 1);
            col.SetAttributeValue("max", next);
            col.SetAttributeValue("hidden", hide[first] ? "1" : null);
            if (!hide[first] && (double?)col.Attribute("width") == 0) {
                col.Attribute("width").Remove();
                col.Attribute("customWidth")?.Remove();
            }
            cols.Add(col);
        }
        if (cols.HasElements) cols.WriteTo(writer);
    }

    public sealed record PageSettings(string Orientation = null, bool? BlackAndWhite = null,
                                      double? Top = null, double? Bottom = null, double? Left = null, double? Right = null) {
        internal static readonly PageSettings Defaults = new("portrait", false, 0.75, 0.75, 0.5, 0.5);

        // OOXML margins are measured in inches. Preserve printer-specific data,
        // header/footer offsets, paper size, scaling and any extension fields.
        internal XElement Margins(XElement existing) {
            var element = existing ?? new XElement(S + "pageMargins", new XAttribute("header", 0.3), new XAttribute("footer", 0.3));
            void Set(string key, double? value, double? fallback) {
                if (value == null && element.Attribute(key) != null) return;
                double n = value ?? fallback.Value;
                if (!(n >= 0 && n <= 100)) throw new Exception("Invalid print margin.");
                element.SetAttributeValue(key, n);
            }
            Set("left", Left, Defaults.Left);
            Set("right", Right, Defaults.Right);
            Set("top", Top, Defaults.Top);
            Set("bottom", Bottom, Defaults.Bottom);
            return element;
        }

        internal XElement Setup(XElement existing) {
            var element = existing ?? new XElement(S + "pageSetup");
            if (Orientation != null) {
                if (Orientation is not ("portrait" or "landscape")) throw new Exception("Invalid page orientation.");
                element.SetAttributeValue("orientation", Orientation);
            }
            if (BlackAndWhite != null) element.SetAttributeValue("blackAndWhite", BlackAndWhite.Value ? 1 : 0);
            return element;
        }
    }

    // Rearrange existing anchors only, after the normal row/column shifts. Swaps are simultaneous.
    // Keep every relationship, internal location and tooltip exactly as the worksheet supplied them.
    static void MoveHyperlinks(XElement links, List<HyperlinkMove> moves) {
        const string error = "The worksheet hyperlinks have changed. Undo the sort and sort these cells in Excel.";
        var pending = new Dictionary<(int, int), (int, int)>();
        foreach (var m in moves) {
            if (m == null || m.ToCol < 0 || m.ToCol >= MaxCols || m.ToRow < 0 || m.ToRow >= MaxRows ||
                !pending.TryAdd((m.FromCol, m.FromRow), (m.ToCol, m.ToRow))) throw new Exception(error);
        }
        var occupied = new HashSet<(int, int)>();
        foreach (var link in links.Elements(S + "hyperlink")) {
            var cell = FormulaResultRegion((string)link.Attribute("ref"));
            if (cell == null || cell.FirstColumn != cell.LastColumn || cell.FirstRow != cell.LastRow) throw new Exception(error);
            var old = (cell.FirstColumn, cell.FirstRow);
            if (pending.Remove(old, out var next)) link.SetAttributeValue("ref", ColumnName(next.Item1 + 1) + (next.Item2 + 1).ToString(CultureInfo.InvariantCulture));
            else next = old;
            if (!occupied.Add(next)) throw new Exception(error);
        }
        if (pending.Count != 0) throw new Exception(error);
    }

    static void WriteLayout(Stream from, Stream into, WorksheetEdit edit, StyleWriter styles, string drawing) {
        using var reader = XmlReader.Create(from);
        using var writer = XmlWriter.Create(into, PartSettings());
        bool visibility = edit.HiddenSpans != null;
        var rows = visibility ? Intervals(edit.HiddenSpans, false) : new();
        bool byDefault = rows.Sum(s => s.Last - s.First + 1) > MaxRows / 2;
        XElement format = null, cols = null;
        bool changeColumns = visibility || edit.Widths?.Count > 0;
        bool changeView = edit.Freeze != null || edit.Settings != null;
        bool originalDefault = false;
        void WriteView(XElement views) {
            ChangeView(views, edit);
            views.WriteTo(writer);
            changeView = false;
        }
        void WriteLegacy() {
            new XElement(S + "legacyDrawing", new XAttribute(XNamespace.Xmlns + "r", Rel.NamespaceName), new XAttribute(Rel + "id", drawing)).WriteTo(writer);
            drawing = null;
        }
        bool pendingLock = edit.Locked == true;
        bool margins = edit.PageSetup != null, setup = margins;
        void WritePage(XElement existing = null) {
            if (margins) {
                edit.PageSetup.Margins(existing?.Name == S + "pageMargins" ? existing : null).WriteTo(writer);
                margins = false;
            }
            if (setup && existing?.Name != S + "pageMargins") {
                edit.PageSetup.Setup(existing).WriteTo(writer);
                setup = false;
            }
        }
        if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "worksheet" || reader.NamespaceURI != MainNs)
            throw new Exception("The worksheet layout could not be read.");
        writer.WriteStartElement(reader.Prefix, reader.LocalName, MainNs);
        writer.WriteAttributes(reader, false);
        reader.Read();
        bool dataWritten = false, linksWritten = false;
        var filter = edit.FilterChanged && edit.AutoFilter != null ? FilterElement(edit.AutoFilter,edit.HiddenSpans) : null;
        bool filterMode = edit.FilterChanged;
        void WriteFilter() {
            filter?.WriteTo(writer);
            filter = null;
        }
        while (!reader.EOF && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == 0)) {
            if (reader.NodeType != XmlNodeType.Element || reader.NamespaceURI != MainNs) { writer.WriteNode(reader, false); continue; }
            if (filterMode) {
                filterMode = false;
                if (reader.LocalName == "sheetPr") {
                    var properties = (XElement)XNode.ReadFrom(reader);
                    properties.SetAttributeValue("filterMode", filter != null ? "1" : null);
                    properties.WriteTo(writer);
                    continue;
                }
                if (filter != null) new XElement(S+"sheetPr", new XAttribute("filterMode",1)).WriteTo(writer);
            }
            if (edit.FilterChanged && reader.LocalName == "autoFilter") { reader.Skip(); continue; }
            if (edit.FilterChanged && reader.LocalName == "tableParts") throw new Exception("This worksheet contains an Excel table.");
            if (changeView && reader.LocalName is "sheetFormatPr" or "cols" or "sheetData") WriteView(new XElement(S + "sheetViews"));
            if (reader.LocalName == "sheetData") {
                if (visibility && (format != null || byDefault)) {
                    format ??= new XElement(S + "sheetFormatPr", new XAttribute("defaultRowHeight", 15));
                    format.SetAttributeValue("zeroHeight", byDefault ? "1" : null);
                    if ((double?)format.Attribute("defaultRowHeight") == 0) format.SetAttributeValue("defaultRowHeight", 15);
                    format.WriteTo(writer);
                }
                if (changeColumns)
                    WriteLayoutColumns(writer, cols ?? new XElement(S + "cols"), visibility ? Intervals(edit.HiddenSpans, true) : null, edit.Widths);
                if (visibility || edit.Styles?.Count > 0)
                    WriteLayoutRows(reader, writer, visibility ? rows : null, visibility ? byDefault : originalDefault, styles, edit.Styles);
                else writer.WriteNode(reader, false);
                dataWritten = true;
            } else if (changeView && reader.LocalName == "sheetViews") WriteView((XElement)XNode.ReadFrom(reader));
            else if (reader.LocalName == "sheetFormatPr") {
                format = (XElement)XNode.ReadFrom(reader);
                originalDefault = XmlFlag(format, "zeroHeight") || (double?)format.Attribute("defaultRowHeight") == 0;
                if (!visibility) format.WriteTo(writer);
            } else if (changeColumns && reader.LocalName == "cols") {
                if (cols != null) throw new Exception("Multiple column formatting sections. Correct them in Excel first.");
                cols = (XElement)XNode.ReadFrom(reader);
            } else if (edit.Locked != null && reader.LocalName == "sheetProtection") {
                var protection = (XElement)XNode.ReadFrom(reader);
                protection.SetAttributeValue("sheet", pendingLock ? "1" : "0");
                protection.WriteTo(writer);
                pendingLock = false;
            } else {
                if (pendingLock && dataWritten && reader.LocalName != "sheetCalcPr") Protect();
                if (filter != null && dataWritten && reader.LocalName is not ("sheetCalcPr" or "sheetProtection" or "protectedRanges" or "scenarios")) WriteFilter();
                if (edit.HyperlinkMoves?.Count > 0 && reader.LocalName == "hyperlinks") {
                    if (linksWritten) throw new Exception("Duplicate worksheet hyperlinks. Sort these cells in Excel.");
                    var links = (XElement)XNode.ReadFrom(reader);
                    MoveHyperlinks(links, edit.HyperlinkMoves);
                    links.WriteTo(writer);
                    linksWritten = true;
                    continue;
                }
                if (setup && reader.LocalName is "pageMargins" or "pageSetup") {
                    WritePage((XElement)XNode.ReadFrom(reader));
                    continue;
                }
                if (setup && reader.LocalName is "headerFooter" or "rowBreaks" or "colBreaks" or "customProperties" or
                    "cellWatches" or "ignoredErrors" or "smartTags" or "drawing" or "legacyDrawing" or "legacyDrawingHF" or
                    "picture" or "oleObjects" or "controls" or "webPublishItems" or "tableParts" or "extLst") WritePage();
                if (drawing != null && reader.LocalName is "legacyDrawingHF" or "picture" or "oleObjects" or "controls" or "webPublishItems" or "tableParts" or "extLst")
                    WriteLegacy();
                writer.WriteNode(reader, false);
            }
        }
        if (!dataWritten) throw new Exception("The worksheet has no sheet data.");
        if (!linksWritten && edit.HyperlinkMoves?.Count > 0) throw new Exception("The worksheet hyperlinks are missing. Undo the sort and sort these cells in Excel.");
        if (pendingLock) Protect();
        WriteFilter();
        if (setup) WritePage();
        if (drawing != null) WriteLegacy();
        writer.WriteEndElement();
        void Protect() {
            new XElement(S + "sheetProtection", new XAttribute("sheet", 1)).WriteTo(writer);
            pendingLock = false;
        }
    }

    static void WriteLayoutRows(XmlReader reader, XmlWriter writer, List<HiddenSpan> rows, bool byDefault, StyleWriter styles, List<CellStyle> edits) {
        foreach (var e in edits ?? new()) if (e.Col < 0 || e.Col >= MaxCols || e.Row < 0 || e.Row >= MaxRows)
            throw new Exception("Invalid cell style position.");
        var formats = (edits ?? new()).GroupBy(e => e.Row).OrderBy(g => g.Key).GetEnumerator();
        bool pending = formats.MoveNext();
        void Format(XElement row, int r) {
            var cells = new SortedDictionary<int,XElement>();
            int c = 0;
            foreach (var cell in row.Elements(S + "c")) {
                c = cell.Attribute("r") == null ? c + 1 : ParseAddress((string)cell.Attribute("r")).col;
                cell.SetAttributeValue("r", ColumnName(c) + (r+1).ToString(CultureInfo.InvariantCulture));
                cells.Add(c - 1, cell);
            }
            foreach (var style in formats.Current) {
                if (!cells.TryGetValue(style.Col, out var cell))
                    cells[style.Col] = cell = new XElement(S + "c", new XAttribute("r", ColumnName(style.Col + 1) + (r+1).ToString(CultureInfo.InvariantCulture)));
                styles.Apply(cell, style);
            }
            row.Attribute("spans")?.Remove();
            row.Elements(S + "c").Remove();
            row.AddFirst(cells.Values);
            pending = formats.MoveNext();
        }
        int at = 0, next = 0, original = 0;
        bool Hidden(int r) {
            if (rows == null) return byDefault;
            while (at < rows.Count && rows[at].Last < r) at++;
            return at < rows.Count && rows[at].First <= r;
        }
        void Gaps(int end) {
            while (next < end) {
                if (pending && formats.Current.Key == next) {
                    var row = new XElement(S + "row", new XAttribute("r", next + 1));
                    if (Hidden(next)) row.SetAttributeValue("hidden", "1");
                    Format(row, next);
                    row.WriteTo(writer);
                    next++;
                } else if (Hidden(next) == byDefault) {
                    int until = rows == null ? MaxRows : byDefault ? rows[at].Last + 1 : at < rows.Count ? rows[at].First : MaxRows;
                    next = Math.Min(end, pending ? Math.Min(until, formats.Current.Key) : until);
                } else {
                    writer.WriteStartElement("row", MainNs);
                    writer.WriteAttributeString("r", (++next).ToString(CultureInfo.InvariantCulture));
                    if (!byDefault) writer.WriteAttributeString("hidden", "1");
                    writer.WriteEndElement();
                }
            }
        }
        bool empty = reader.IsEmptyElement;
        writer.WriteStartElement(reader.Prefix, "sheetData", MainNs);
        writer.WriteAttributes(reader, false);
        int depth = reader.Depth;
        reader.Read();
        if (!empty) {
            while (!reader.EOF && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)) {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "row" || reader.NamespaceURI != MainNs) {
                    writer.WriteNode(reader, false);
                    continue;
                }
                original = int.TryParse(reader.GetAttribute("r"), out int rn) ? rn : original + 1;
                if (original <= next || original > MaxRows) throw new Exception("The worksheet has out-of-order rows.");
                Gaps(original - 1);
                bool hidden = rows != null && Hidden(original - 1);
                if (pending && formats.Current.Key == original - 1) {
                    var row = (XElement)XNode.ReadFrom(reader);
                    row.SetAttributeValue("r", original);
                    if (rows != null) {
                        row.SetAttributeValue("hidden", hidden ? "1" : null);
                        if (!hidden && (double?)row.Attribute("ht") == 0) {
                            row.Attribute("ht").Remove(); row.Attribute("customHeight")?.Remove();
                        }
                    }
                    Format(row, original - 1);
                    row.WriteTo(writer);
                    next = original;
                    continue;
                }
                bool rowEmpty = reader.IsEmptyElement;
                bool dropHeight = rows != null && !hidden && double.TryParse(reader.GetAttribute("ht"), NumberStyles.Float, CultureInfo.InvariantCulture, out double ht) && ht == 0;
                writer.WriteStartElement(reader.Prefix, "row", MainNs);
                writer.WriteAttributeString("r", original.ToString(CultureInfo.InvariantCulture));
                if (hidden) writer.WriteAttributeString("hidden", "1");
                if (reader.MoveToFirstAttribute()) {
                    do {
                        if (reader.NamespaceURI.Length == 0 && (reader.LocalName == "r" || rows != null && reader.LocalName == "hidden" || dropHeight && reader.LocalName is "ht" or "customHeight")) continue;
                        writer.WriteAttributeString(reader.Prefix, reader.LocalName, reader.NamespaceURI, reader.Value);
                    } while (reader.MoveToNextAttribute());
                    reader.MoveToElement();
                }
                reader.Read();
                if (!rowEmpty) {
                    while (!reader.EOF && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth + 1)) writer.WriteNode(reader, false);
                    reader.Read();
                }
                writer.WriteEndElement();
                next = original;
            }
            reader.Read();
        }
        Gaps(MaxRows);
        writer.WriteEndElement();
    }
}
