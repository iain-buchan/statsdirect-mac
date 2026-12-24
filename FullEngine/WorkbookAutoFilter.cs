using System;
using System.Collections.Generic;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;

public static partial class WorkbookIO {
    public sealed record FilterRange([property: JsonRequired] int X, [property: JsonRequired] int Y,
        [property: JsonRequired] int Width, [property: JsonRequired] int Height);
    public sealed record SheetFilter(FilterRange Range, [property: JsonRequired] int Column, bool Header,
        string Mode, string Query, List<HiddenSpan> PreviousSpans);

    static void CheckFilters(List<WorksheetEdit> edits, Dictionary<string, bool> filters) {
        foreach (var edit in edits ?? new()) {
            if (!edit.FilterChanged) {
                if (edit.AutoFilter != null) throw new ArgumentException("Missing worksheet filter change.");
                continue;
            }
            if (edit.SourceName != null && filters?.GetValueOrDefault(edit.SourceName) == true)
                throw new ArgumentException("This worksheet contains an Excel filter or table. Change the filter in Excel.");
            if (edit.HiddenSpans == null) throw new ArgumentException("Missing worksheet visibility for the filter.");
        }
    }

    // Excel's row.hidden flag combines two states. Record the original manual rows
    // and the resulting visibility within the data range only. No cell data or
    // custom package parts. If another editor strips the comment or changes the
    // filter or visibility, preserve the Excel filter and never take ownership.
    const string FilterPrefix = "StatsDirect AutoFilter 1 ";
    sealed record FilterMarker(SheetFilter Filter, byte[] Rows);

    static XElement FilterElement(SheetFilter filter, List<HiddenSpan> spans) {
        var r = filter.Range;
        if (r == null || r.Width < 1 || r.Height < 2 || r.X < 0 || r.Y < 0 ||
            r.X > MaxCols - r.Width || r.Y > MaxRows - r.Height ||
            filter.Column < r.X || filter.Column >= r.X + r.Width || filter.PreviousSpans == null)
            throw new ArgumentException("Invalid worksheet filter range.");
        if (!filter.Header) throw new ArgumentException("Excel filters need a header. Remove the filter or apply it with a header before saving.");
        var columns = Intervals(spans, true);
        if (!columns.SequenceEqual(Intervals(filter.PreviousSpans, true)) ||
            columns.Any(s => s.First <= filter.Column && s.Last >= filter.Column))
            throw new ArgumentException("Choose a visible column for the worksheet filter.");
        var rows = Intervals(spans, false);
        var prior = Intervals(filter.PreviousSpans, false);
        // Use two bits per data row, including matching rows and gaps. The first
        // bit is set for manual rows, the second for any currently hidden row.
        var bits = new byte[(r.Height + 3) / 4];
        void Mark(List<HiddenSpan> list, int flag) {
            foreach (var span in list) {
                int end = Math.Min(r.Y + r.Height - 1, span.Last);
                for (int row = Math.Max(r.Y, span.First); row <= end; row++) {
                    int n = row - r.Y;
                    bits[n / 4] |= (byte)(flag << (n % 4 * 2));
                }
            }
        }
        Mark(prior, 1); Mark(rows, 2);
        bool hadVisibleData = false;
        for (int n = 1; n < r.Height; n++) {
            int state = (bits[n / 4] >> (n % 4 * 2)) & 3;
            if (state == 1) throw new ArgumentException("A filter cannot unhide a manually hidden row.");
            if (state != 3) hadVisibleData = true;
        }
        if ((bits[0] & 3) != 0 || !hadVisibleData)
            throw new ArgumentException("Select a visible header and at least one visible data row.");
        IEnumerable<HiddenSpan> Outside(List<HiddenSpan> list) {
            foreach (var span in list) {
                if (span.First < r.Y) yield return span with { Last = Math.Min(span.Last,r.Y-1) };
                if (span.Last >= r.Y+r.Height) yield return span with { First = Math.Max(span.First,r.Y+r.Height) };
            }
        }
        if (!Outside(prior).SequenceEqual(Outside(rows)))
            throw new ArgumentException("The filter changed visibility outside its selection.");
        if (filter.Mode is "blank" or "nonblank") filter = filter with { Query = "" };
        else if (filter.Mode is not ("contains" or "equals") || string.IsNullOrEmpty(filter.Query) ||
            filter.Query.Length > 255 || filter.Query.Any(char.IsControl))
            throw new ArgumentException("Invalid worksheet filter criterion.");
        string value = filter.Query.Replace("~","~~").Replace("*","~*").Replace("?","~?");
        if (filter.Mode == "contains") value = "*" + value + "*";
        if (value.Length > 255) throw new ArgumentException("Shorten the filter value before saving in Excel format.");
        var criterion = filter.Mode == "blank" ? new XElement(S+"filters", new XAttribute("blank",1))
            : new XElement(S+"customFilters",new XElement(S+"customFilter",
                new XAttribute("operator",filter.Mode == "nonblank" ? "notEqual" : "equal"), new XAttribute("val",value)));
        var marker = new FilterMarker(filter with { PreviousSpans = null }, bits);
        string reference = FormattableString.Invariant($"{ColumnName(r.X+1)}{r.Y+1}:{ColumnName(r.X+r.Width)}{r.Y+r.Height}");
        return new XElement(S+"autoFilter",new XAttribute("ref",reference),
            new XComment(FilterPrefix + Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(marker, json))),
            new XElement(S+"filterColumn",new XAttribute("colId",filter.Column-r.X),criterion));
    }

    static bool TableFiltersActive(ZipArchive source, string sheet) {
        bool found = false;
        foreach (var (_,part) in PartRelations(source,sheet).Where(r => r.type.EndsWith("/table"))) {
            var entry = Entry(source,part);
            if (entry == null) return true;
            found = true;
            try {
                using var input = entry.Open();
                using var xml = XmlReader.Create(input);
                if (xml.ReadToFollowing("filterColumn",MainNs)) return true;
            } catch (XmlException) { return true; }
        }
        return !found;
    }

    // Compare just the small set of elements we write, without materialising
    // arbitrary filter lists from other applications.
    static bool SameFilter(XmlReader actual, XElement expected) {
        using var wanted = expected.CreateReader();
        wanted.Read(); // The range and attribute count were checked separately.
        while (wanted.Read()) {
            if (actual.NodeType != wanted.NodeType || actual.LocalName != wanted.LocalName ||
                actual.NamespaceURI != wanted.NamespaceURI || actual.Value != wanted.Value ||
                actual.AttributeCount != wanted.AttributeCount || actual.IsEmptyElement != wanted.IsEmptyElement)
                return false;
            if (wanted.MoveToFirstAttribute()) {
                do {
                    if (actual.GetAttribute(wanted.LocalName,wanted.NamespaceURI) != wanted.Value) return false;
                } while (wanted.MoveToNextAttribute());
                wanted.MoveToElement();
            }
            if (actual.Depth == 0) return true;
            if (!actual.Read()) return false;
        }
        return false;
    }

    static SheetFilter ReadFilter(XmlReader reader, List<HiddenSpan> spans, out bool active) {
        active = !reader.IsEmptyElement;
        if (reader.AttributeCount != 1 || reader.GetAttribute("ref") is not string reference) return null;
        using var subtree = reader.ReadSubtree();
        if (!subtree.Read() || !subtree.Read() || subtree.NodeType == XmlNodeType.EndElement) { active = false; return null; }
        // Less than 480 kB even with two bits per row across a full Excel column,
        // including JSON and base64 encoding and the longest supported criterion.
        if (subtree.NodeType != XmlNodeType.Comment ||
            !subtree.Value.StartsWith(FilterPrefix,StringComparison.Ordinal) || subtree.Value.Length > 480000) return null;
        try {
            var marker = JsonSerializer.Deserialize<FilterMarker>(Convert.FromBase64String(subtree.Value[FilterPrefix.Length..]), json);
            if (marker?.Filter?.Range is not FilterRange r || r.Height < 2 || r.Height > MaxRows ||
                r.Y < 0 || r.Y > MaxRows - r.Height || marker.Rows?.Length != (r.Height + 3) / 4) return null;
            var before = new List<HiddenSpan>();
            foreach (var span in spans) {
                if (span.Columns || span.Last < r.Y || span.First >= r.Y+r.Height) { before.Add(span); continue; }
                int start = span.First;
                for (int row = Math.Max(r.Y,span.First); row <= Math.Min(r.Y+r.Height-1,span.Last); row++) {
                    int n = row - r.Y;
                    if ((marker.Rows[n/4] & (1 << (n % 4 * 2))) != 0) continue;
                    if (start < row) before.Add(new HiddenSpan(false,start,row-1));
                    start = row+1;
                }
                if (start <= span.Last) before.Add(new HiddenSpan(false,start,span.Last));
            }
            var filter = marker.Filter with { PreviousSpans = before };
            var expected = FilterElement(filter,spans);
            return (string)expected.Attribute("ref") == reference && SameFilter(subtree,expected) ? filter : null;
        } catch (Exception e) when (e is JsonException or FormatException or ArgumentException) { return null; }
    }
}
