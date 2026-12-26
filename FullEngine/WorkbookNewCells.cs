using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

public static partial class WorkbookIO {
    // As in Excel and in StatsDirect for Windows, new cells look like the cells above them, or like those on their left where cells move to
    // the right. A new row has the height of the row above it, but is never hidden. What is inserted at the first row or column is plain.
    // From the left they take no number format, for the reason given at InsertedCellStyles. Directly below the headings of an Excel table
    // the number format is that of the data. The page does the same (inheritLook in Grid/worksheet-shifts.mjs).
    sealed class NewCells {
        readonly Shift step;
        readonly ColumnReferences refs;
        readonly List<ShiftedTable> tables;
        readonly SortedDictionary<int, string> above = new();       // the styles of the cells above, by column
        readonly Dictionary<int, string> left = new();              // those of the cells on the left, by row
        // What an empty cell that the file leaves out shows: the style of its row, or else of its column.
        readonly Dictionary<int, string> styledRows = new();
        readonly List<(int first, int last, string style)> styledColumns = new();
        readonly List<XAttribute> height = new();
        int level, nextLevel;                                       // the outline levels of the rows on both sides

        public NewCells(Shift step, ColumnReferences refs) {
            this.step = step; this.refs = refs;
            tables = refs.Tables.Where(t => t.Grows).OrderBy(t => t.Left).ToList();
        }

        public void ReadColumns(XmlReader col) {
            if (col.GetAttribute("style") is string style && style != "0") styledColumns.Add((int.Parse(col.GetAttribute("min")), int.Parse(col.GetAttribute("max")), style));
        }
        public void ReadRow(XmlReader row, int index) {
            if (!step.Vertical || index < step.Start - 1 || index >= step.Start + step.Size) return;
            if (row.GetAttribute("customFormat") is "1" or "true") styledRows[index] = row.GetAttribute("s") ?? "0";
            if (index > step.Start) return;
            int outline = int.TryParse(row.GetAttribute("outlineLevel"), out int found) ? found : 0;
            if (index == step.Start) { nextLevel = outline; return; }
            level = outline;
            foreach (string name in new[] { "ht", "customHeight" })
                if (row.GetAttribute(name) is string value) height.Add(new(name, value));
        }
        public void ReadCell(int row, int col, string style) {
            if (step.Vertical) { if (row == step.Start - 1 && step.InBand(col)) above[col] = style ?? "0"; }
            else if (col == step.Start - 1 && step.InBand(row)) left[row] = style ?? "0";
        }
        string ColumnStyle(int col) {
            foreach (var (first, last, style) in styledColumns) if (col >= first && col <= last) return style;
            return "0";
        }
        static XElement Cell(int row, int col, string style) =>
            new(S + "c", new XAttribute("r", ColumnName(col) + row.ToString(CultureInfo.InvariantCulture)), new XAttribute("s", style));

        // The new rows, or the cells that new cells below others need in rows that may exist already.
        public IEnumerable<(int index, XElement row)> Rows() {
            if (!step.Vertical) yield break;
            string rowStyle = styledRows.GetValueOrDefault(step.Start - 1);
            string Look(int col) => above.GetValueOrDefault(col) ?? rowStyle ?? ColumnStyle(col);
            foreach (var table in tables.Where(t => t.BelowHeadings))
                for (int col = table.Left; col <= table.Right; col++) {
                    string heading = Look(col), style = refs.Styles?.WithNumberFormat(heading, table.StyleOf(col)) ?? heading;
                    if (style == heading) continue;
                    above[col] = style;
                    refs.Told?.Below.Add(col);
                }
            var attributes = new List<XAttribute>();
            if (step.Whole) {
                attributes.AddRange(height);
                if (rowStyle != null) attributes.AddRange(new XAttribute[] { new("s", rowStyle), new("customFormat", 1) });
                if (Math.Min(level, nextLevel) is var shared and > 0) attributes.Add(new("outlineLevel", shared));
            }
            // Only the cells that would not look like that by themselves.
            var columns = step.Whole || styledRows.Count == 0 ? above.Keys.ToList() : Enumerable.Range(step.Col + 1, step.Width).ToList();
            var needed = new Dictionary<string, List<(int col, string look)>>();
            for (int row = step.Start; row < step.Start + step.Size; row++) {
                string own = step.Whole ? rowStyle : styledRows.GetValueOrDefault(row);
                if (!needed.TryGetValue(own ?? "", out var looks))
                    needed[own ?? ""] = looks = columns.Select(col => (col, look: Look(col))).Where(c => c.look != (own ?? ColumnStyle(c.col))).ToList();
                var cells = looks.ToDictionary(c => c.col, c => Cell(row, c.col, c.look));
                foreach (var (col, cell) in tables.SelectMany(t => t.Fill(row, refs.Told))) {
                    if (Look(col) is var look && look != "0") cell.SetAttributeValue("s", look);
                    cells[col] = cell;
                }
                if (cells.Count == 0 && attributes.Count == 0) { if (step.Whole || styledRows.Count == 0) yield break; continue; }
                yield return (row, new XElement(S + "row", new XAttribute("r", row), attributes, cells.OrderBy(c => c.Key).Select(c => c.Value)));
            }
        }
        // The new cells of a row whose cells move to the right.
        public void Beside(XElement row, int index) {
            if (step.Vertical || !step.InBand(index)) return;
            string own = (string)row.Attribute("customFormat") is "1" or "true" ? (string)row.Attribute("s") ?? "0" : null;
            string look = left.GetValueOrDefault(index) ?? own ?? ColumnStyle(step.Start - 1);
            look = refs.Styles?.WithoutNumberFormat(look) ?? look;
            MergeRowCells(row, Enumerable.Range(step.Start, step.Size).Where(col => look != (own ?? ColumnStyle(col))).Select(col => Cell(index, col, look)).ToList());
        }
    }
}
