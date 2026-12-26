using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using ClosedXML.Parser;

public static partial class WorkbookIO {
    // What a table gives new cells, for the page, which counts from 0: the formulas of a calculated column, whose text is left out where they
    // are a great many; the heading of a new column. Below: new cells right under a heading take the number format of the data below them.
    public sealed record FilledColumn(int Sheet, int Col, int Row, int Count, List<string> Formulas = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Below = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string Heading = null);
    // The same as it is found, counted from 1 in the changed worksheet. Of several insertions only the last one is told: the page has the others.
    sealed class TableGifts {
        public SortedDictionary<int, List<string>> Formulas { get; } = new();
        public List<int> Below { get; } = new();
        public List<(string sheet, int row, int col, string name)> Headings { get; } = new();
        public IEnumerable<FilledColumn> Rows(int sheet, Shift step) =>
            Formulas.Select(c => new FilledColumn(sheet, c.Key - 1, step.Start - 1, c.Value.Count, c.Value.Count > 10000 ? null : c.Value))
                .Concat(Below.Select(col => new FilledColumn(sheet, col - 1, step.Start - 1, step.Size, Below: true)));
    }

    // Rows inserted in an Excel table and deleted from it, and columns deleted from it, as desktop Excel 16 does them (tried on
    // 26 December 2026). Positions count from 1 and are those before the shift, unless they are called new.
    sealed class ShiftedTable {
        public string Part { get; private init; }
        public XDocument Document { get; private init; }
        public int Left { get; private init; }
        public int Right => right;
        public bool Grows { get; private set; }     // the inserted rows become data rows of the table
        Shift step;
        string sheet, address;
        int top, bottom, right;
        int first, last;                            // its data rows
        bool cut;                                   // it loses some of its rows or columns
        bool totals;                                // it loses its totals row
        int newFirst, newLast, newTop, newBottom;
        readonly HashSet<string> lost = new(StringComparer.OrdinalIgnoreCase);
        List<string> headings;                      // of all its columns, once it is to lose some
        // The cells of the data row beside the new ones: how they look, and Excel's mark of a formula with a dynamic array.
        readonly Dictionary<int, (string style, string metadata)> looks = new();

        XElement Root => Document.Root;
        string Name => (string)Root.Attribute("displayName") ?? (string)Root.Attribute("name");
        IEnumerable<XElement> Fields => Root.Element(S + "tableColumns")?.Elements(S + "tableColumn") ?? Enumerable.Empty<XElement>();

        static string Heading(XElement field) => Unescape((string)field.Attribute("name") ?? "");

        public static List<ShiftedTable> Read(ZipArchive source, SheetInfo info, Shift step) {
            var tables = PartRelations(source, info.Entry).Where(r => r.type.EndsWith("/table")).Select(r => Read(source, r.part, info.Name, step)).ToList();
            // Excel refuses this too. One of them can still change by its own cells.
            if (tables.Count(t => t.Grows || t.cut && step.Vertical) > 1)
                throw new Exception("These rows run through two Excel tables. Select cells across the whole width of one table, and shift them " + (step.Insert ? "down." : "up."));
            return tables;
        }

        static ShiftedTable Read(ZipArchive source, string part, string sheet, Shift step) {
            var document = ReadXml(source, part);
            var root = document.Root;
            string address = (string)root.Attribute("ref");
            if (FormulaResultRegion(address) is not { } region) throw new Exception("Cannot safely move an Excel table. Make this change in Excel.");
            int headings = (int?)root.Attribute("headerRowCount") ?? 1, totals = (int?)root.Attribute("totalsRowCount") ?? 0;
            var table = new ShiftedTable {
                Part = part, Document = document, step = step, sheet = sheet, address = address, Left = region.FirstColumn + 1, right = region.LastColumn + 1,
                top = region.FirstRow + 1, bottom = region.LastRow + 1, first = region.FirstRow + 1 + headings, last = region.LastRow + 1 - totals
            };
            table.Check(source, headings, totals);
            return table;
        }

        void Check(ZipArchive source, int headings, int footers) {
            int from = step.Vertical ? top : Left, to = step.Vertical ? bottom : right, end = step.Start + step.Size - 1;
            bool across = step.InBand(step.Vertical ? Left : top) && step.InBand(step.Vertical ? right : bottom);
            Grows = across && step is { Insert: true, Vertical: true } && step.Start > from && step.Start <= to;
            cut = across && !step.Insert && step.Start <= to && end >= from;
            if (!Grows && !cut) { step.Intact(address, "an Excel table"); return; }     // it stays, or moves as a whole
            if (cut && step.Covers(from, to)) throw new Exception($"This would delete an Excel table ({address}). Delete it in Excel first.");
            if (cut && step.Vertical) {
                if (headings > 0 && step.Start < first) throw new Exception($"The headings of an Excel table ({address}) cannot be deleted. Delete rows below them, or the table in Excel.");
                if (step.Start <= first && end >= last) throw new Exception($"An Excel table ({address}) keeps at least one row of data. Leave one in it, or delete the table in Excel.");
                totals = footers > 0 && end > last;
            }
            if (cut && !step.Vertical) CheckColumns(source, end);
            (newTop, newBottom) = step.Vertical ? step.Follow(top, bottom).Value : (top, bottom);
            newFirst = newTop + headings;
            newLast = newBottom - (totals ? 0 : footers);
        }

        void CheckColumns(ZipArchive source, int end) {
            var fields = Fields.ToList();
            if (fields.Count != right - Left + 1) throw new Exception("An Excel table has inconsistent column definitions. Repair the workbook in Excel before deleting columns.");
            if (PartRelations(source, Part).Any(r => r.type.EndsWith("/queryTable")))
                throw new Exception($"A query fills this Excel table ({address}). Delete its columns in Excel.");
            var deleted = Enumerable.Range(Left, fields.Count).Where(c => c >= step.Start && c <= end).ToList();
            headings = fields.Select(Heading).ToList();
            lost.UnionWith(deleted.Select(c => headings[c - Left]));
            // Excel shows the rows again that a filter of a deleted column hides. The worksheet cannot tell them from rows hidden by hand.
            if (Root.Descendants(S + "filterColumn").Any(f => f.HasElements && deleted.Contains(Left + (int)f.Attribute("colId"))))
                throw new Exception($"A filter on this column hides rows of an Excel table ({address}). Clear the filter in Excel first.");
            string id = (string)Root.Attribute("id");
            var ids = deleted.Select(c => (string)fields[c - Left].Attribute("id")).ToHashSet();
            foreach (var entry in source.Entries.Where(e => e.FullName.StartsWith("xl/slicerCaches/", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
                if (ReadXml(source, entry.FullName).Descendants().Any(e => e.Name.LocalName == "tableSlicerCache" && (string)e.Attribute("tableId") == id && ids.Contains((string)e.Attribute("column"))))
                    throw new Exception($"A slicer belongs to this column of an Excel table ({address}). Delete the slicer in Excel first.");
        }

        public bool Is(string name) => string.Equals(name, Name, StringComparison.OrdinalIgnoreCase);
        // A reference to a run of columns goes with either end of it, as in Excel. One that has lost only a column in between stays as it is.
        // The headings are read here, since the parser takes a colon in one for the colon of a run.
        public bool Loses(string reference, string from, string to) => lost.Count > 0 &&
            (ReadColumns(reference, reference.IndexOf('[') + 1, headings, false, out _)?.Headings ?? new() { from ?? "", to ?? "" }).Any(lost.Contains);

        // A reference to exactly the data rows takes in every row that is inserted in them, the first and the last included. Any other
        // reference follows its cells, and so does one to a single row: in a table of one row, C3*2 must not become C3:C4*2.
        public ReferenceArea? Stretch(ReferenceArea area, bool rule = false) {
            var p = area.First; var q = area.Second;
            if (!Grows || p.IsRow || p.IsColumn || first == last && !rule) return null;
            if (Math.Min(p.RowValue, q.RowValue) != first || Math.Max(p.RowValue, q.RowValue) != last ||
                Math.Min(p.ColumnValue, q.ColumnValue) < Left || Math.Max(p.ColumnValue, q.ColumnValue) > right) return null;
            RowCol Low(RowCol c) => At(c, newFirst); RowCol High(RowCol c) => At(c, newLast);
            return p.RowValue <= q.RowValue ? new(Low(p), High(q)) : new(High(p), Low(q));
        }
        static RowCol At(RowCol c, int row) => new(c.RowType, row, c.ColumnType, c.ColumnValue, c.Style);

        // The formula of a calculated column is written for the first data row. In it, a reference to a row without $ keeps its distance.
        public ReferenceArea? InColumnFormula(ReferenceArea area) {
            var p = area.First; var q = area.Second;
            if (p.IsColumn) return area;
            if (p.RowType != ReferenceAxisType.Relative && q.RowType != ReferenceAxisType.Relative) return Stretch(area) ?? step.Transform(area);
            int Row(RowCol c) => c.RowType == ReferenceAxisType.Relative ? c.RowValue + newFirst - first :
                !step.InBand(c.ColumnValue) ? c.RowValue : Grows && c.RowValue == first ? newFirst : step.Near(c.RowValue);
            int a = Row(p), b = Row(q);
            return a < 1 || b < 1 || a > MaxRows || b > MaxRows ? null : new(At(p, a), At(q, b));
        }

        // Whether new rows go in front of an area that is exactly its data rows.
        public bool GrowsAbove(FormulaRegion area) => Grows && step.Start == first && area.FirstRow + 1 == first && area.LastRow + 1 == last &&
            area.FirstColumn + 1 >= Left && area.LastColumn + 1 <= right;

        // The data row beside the new ones: the one above, or the first one where the rows go directly below the headings.
        public bool BelowHeadings => Grows && step.Start == first;
        public string StyleOf(int col) => looks.GetValueOrDefault(col).style;
        public bool Shows(int row, int col) => Grows && row == (step.Start > first ? step.Start - 1 : first) && col >= Left && col <= right;
        public void Look(int col, string style, string metadata) => looks[col] = (style, metadata);

        // A range of the table's own parts: its filter, its sort order and that of its query. Null when all of it is deleted.
        string Own(string range) {
            if (FormulaResultRegion(range) is not { } region) return range;
            int a = region.FirstRow + 1, b = region.LastRow + 1, c = region.FirstColumn + 1, d = region.LastColumn + 1;
            if (step.Vertical) {
                bool data = a == first, end = b == last, all = a == top, foot = b == bottom;
                if (step.Follow(a, b) is not (int low, int high)) return null;
                (a, b) = (all ? newTop : data ? newFirst : low, end ? newLast : foot ? newBottom : high);
            } else {
                if (step.Follow(c, d) is not (int low, int high)) return null;
                (c, d) = (low, high);
            }
            string start = ColumnName(c) + a.ToString(CultureInfo.InvariantCulture);
            return a == b && c == d && !range.Contains(':') ? start : start + ":" + ColumnName(d) + b.ToString(CultureInfo.InvariantCulture);
        }

        // The parts of the table that Excel keeps in line with its rows and columns. The rest is adjusted like any other feature.
        public HashSet<XElement> Adjust(XElement root, ColumnReferences refs) {
            var done = new HashSet<XElement>();
            if (!Grows && !cut) return done;
            foreach (var node in root.DescendantsAndSelf().Where(e => e == Root || e.Name.LocalName is "autoFilter" or "sortState" or "sortCondition" or "richSortCondition").ToList()) {
                done.Add(node);
                if (node.Attribute("ref") is not XAttribute range) continue;
                if (Own(range.Value) is string moved) range.Value = moved; else node.Remove();
            }
            root.Descendants().Where(e => e.Name.LocalName == "sortState" && !e.HasElements).ToList().ForEach(e => e.Remove());
            if (root != Root) return done;
            if (Grows) { root.SetAttributeValue("insertRow", null); root.SetAttributeValue("insertRowShift", null); }
            if (totals) {
                root.SetAttributeValue("totalsRowCount", null);
                root.SetAttributeValue("totalsRowShown", 0);
                foreach (var field in Fields) {
                    field.SetAttributeValue("totalsRowLabel", null); field.SetAttributeValue("totalsRowFunction", null);
                    field.Element(S + "totalsRowFormula")?.Remove();
                }
            }
            if (lost.Count > 0) {
                var holder = Root.Element(S + "tableColumns");
                Fields.Where(f => lost.Contains(Heading(f))).ToList().ForEach(f => f.Remove());
                holder.SetAttributeValue("count", Fields.Count());
                foreach (var filter in Root.Descendants(S + "filterColumn").ToList()) {
                    int at = Left + (int)filter.Attribute("colId");
                    if (step.Move(at) is int to && to != 0) filter.SetAttributeValue("colId", to - step.Near(Left)); else filter.Remove();
                }
            }
            if (step.Vertical)
                foreach (var formula in Root.Descendants(S + "calculatedColumnFormula")) {
                    formula.Value = refs.ColumnFormula(formula.Value, sheet, first, this);
                    done.Add(formula);
                }
            return done;
        }

        // The formulas of its calculated columns, and whether each reads the same in every row.
        List<(int col, string text, bool same, bool array)> Calculated() => Fields.Select((field, i) => {
            var formula = field.Element(S + "calculatedColumnFormula");
            string text = formula?.Value.Trim().TrimStart('=') ?? "";
            return (Left + i, text, text == "" || Relocate(text, newFirst, Left + i, newFirst + 1, Left + i) == text, formula != null && XmlFlag(formula, "array"));
        }).Where(c => c.text != "").ToList();
        List<(int col, string text, bool same, bool array)> calculated;

        // The cells of a new row that its calculated columns fill. Excel works out their results.
        public IEnumerable<(int col, XElement cell)> Fill(int row, TableGifts told) {
            foreach (var (col, text, same, array) in calculated ??= Calculated()) {
                string at = ColumnName(col) + row.ToString(CultureInfo.InvariantCulture), formula = same ? text : Relocate(text, newFirst, col, row, col);
                string metadata = looks.GetValueOrDefault(col).metadata;
                if (told != null) {
                    if (!told.Formulas.TryGetValue(col, out var texts)) told.Formulas[col] = texts = new();
                    texts.Add(formula);
                }
                yield return (col, new XElement(S + "c", new XAttribute("r", at),
                    array && metadata != null ? new XAttribute("cm", metadata) : null,
                    new XElement(S + "f", array ? new[] { new XAttribute("t", "array"), new XAttribute("ref", at) } : null, formula)));
            }
        }
    }
}
