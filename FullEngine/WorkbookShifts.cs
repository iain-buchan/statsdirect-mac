using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using ClosedXML.Parser;

public static partial class WorkbookIO {
    // One edit in the coordinates at the time of the edit. Public coordinates
    // are zero-based. All the transforms below operate on one-based Excel XML.
    public sealed record Shift(string Kind, int Col, int Row, int Width, int Height) {
        internal bool Vertical => Kind is "insertRows" or "deleteRows" or "up" or "down";
        internal bool Insert => Kind is "insertRows" or "insertColumns" or "down" or "right";
        internal bool Whole => Kind is "insertRows" or "deleteRows" or "insertColumns" or "deleteColumns";
        internal int Start => (Vertical ? Row : Col) + 1;
        internal int Size => Vertical ? Height : Width;
        internal int Edge => Vertical ? MaxRows : MaxCols;
        int BandStart => Whole ? 1 : (Vertical ? Col : Row) + 1;
        int BandEnd => Whole ? (Vertical ? MaxCols : MaxRows) : BandStart + (Vertical ? Width : Height) - 1;
        internal void Check() {
            if (Kind is not ("insertRows" or "deleteRows" or "insertColumns" or "deleteColumns" or "down" or "up" or "right" or "left") ||
                Col < 0 || Row < 0 || Width <= 0 || Height <= 0 || Col > MaxCols - Width || Row > MaxRows - Height ||
                (Insert && Size == Edge))
                throw new Exception("Invalid worksheet shift.");
        }
        internal bool InBand(int cross) => cross >= BandStart && cross <= BandEnd;
        internal int Move(int index, bool clip = false) {
            if (index < Start) return index;
            if (!Insert) return index < Start + Size ? 0 : index - Size;
            if (index + Size > Edge && !clip)
                throw new Exception(Vertical
                    ? "Inserting here would move cells or references beyond Excel's last row."
                    : "Inserting here would move cells or references beyond Excel's last column (XFD).");
            return Math.Min(index + Size, Edge);
        }
        // Where the rows or columns of a range end up: null when none is left. As in Excel, a range that reaches the
        // last row or column goes on reaching it, and an insertion may push cells that a rule covers or reads off the
        // sheet. It may not do that to the contents of a cell, or to what a formula or a name reads.
        internal (int first, int last)? Follow(int first, int last, bool rule = false) {
            if (Covers(first, last) || rule && Insert && first >= Start && first + Size > Edge) return null;
            if (first == 1 && last == Edge) return (first, last);
            int low = Move(first, rule), high = first != last && last == Edge ? Edge : Move(last, rule);
            return (low != 0 ? low : Start, high != 0 ? high : Start - 1);
        }
        // Where a position ends up. What stood in a deleted row or column moves to the one that takes its place.
        internal int Near(int index) => Move(index) is var moved && moved != 0 ? moved : Start;
        internal bool Covers(int first, int last) => !Insert && first >= Start && last < Start + Size;
        internal bool Deletes(int row, int col) => !Insert && InBand(Vertical ? col : row) && Move(Vertical ? row : col) == 0;
        // False when the whole feature goes with the deleted cells.
        internal bool Intact(string address, string feature) {
            var region = FormulaResultRegion(address);
            if (region == null) throw new Exception($"Cannot safely move {feature}. Make this change in Excel.");
            int first = (Vertical ? region.FirstRow : region.FirstColumn) + 1;
            int last = (Vertical ? region.LastRow : region.LastColumn) + 1;
            int a = (Vertical ? region.FirstColumn : region.FirstRow) + 1;
            int b = (Vertical ? region.LastColumn : region.LastRow) + 1;
            if (last < Start || b < BandStart || a > BandEnd) return true;
            bool inside = a >= BandStart && b <= BandEnd;
            if (inside && Covers(first, last)) return false;
            if (first < Start || !Insert && first < Start + Size || !inside)
                throw new Exception($"This would split {feature} ({address}). Choose a position outside it.");
            return true;
        }

        // A range which straddles a partially shifted band would cease to be a
        // rectangle. Never silently widen it. Null when all its cells are deleted.
        internal ReferenceArea? Transform(ReferenceArea area, bool rule = false) {
            var p = area.First; var q = area.Second;
            if (Vertical ? p.IsColumn : p.IsRow) return area;
            int u = Vertical ? p.RowValue : p.ColumnValue, v = Vertical ? q.RowValue : q.ColumnValue;
            int first = Math.Min(u, v), last = Math.Max(u, v);
            if (last < Start) return area;
            if (!Whole) {
                if (Vertical ? p.IsRow : p.IsColumn) throw new Exception("This shift would split a whole-row or whole-column reference.");
                int a = Vertical ? p.ColumnValue : p.RowValue, b = Vertical ? q.ColumnValue : q.RowValue;
                if (Math.Max(a, b) < BandStart || Math.Min(a, b) > BandEnd) return area;
                if (!InBand(a) || !InBand(b)) throw new Exception("This shift would split a rectangular reference. Update it in Excel first.");
            }
            if (Follow(first, last, rule) is not (int low, int high)) return null;
            RowCol At(RowCol c, int value) => new(c.RowType, c.IsColumn ? 0 : Vertical ? value : c.RowValue,
                c.ColumnType, c.IsRow ? 0 : Vertical ? c.ColumnValue : value, c.Style);
            return new ReferenceArea(At(p, u <= v ? low : high), At(q, u <= v ? high : low));
        }
    }

    // Keep the established batched writer for column insertion. Mixed edits are
    // replayed on private intermediate packages, in order, with only two stages
    // live. Values travel in their final coordinates and are applied just once.
    // With hold, the results that Excel saved stay in the file: no cell changes its value or its place. Lost says that a formula
    // refers to a deleted worksheet, so that they no longer hold.
    static string TransformWorkbook(string source, string staging, List<WorksheetEdit> settings, bool tabs,
                                    List<SheetInserts> legacy, List<SheetData> patches, bool hold, out bool lost, List<FilledColumn> filled = null) {
        bool anyLost = false;
        var groups = new List<SheetInserts>(legacy);
        string path = source;
        int pass = 0;
        void Write(List<SheetInserts> inserts, List<WorksheetEdit> changes = null, string sheet = null, Shift step = null, int applied = 0, TableGifts told = null) {
            string next = Path.Combine(staging, $"structure-{++pass}.xlsx");
            anyLost |= InsertWorkbookColumns(path, next, inserts, patches, changes, sheet, step, settings, applied, hold, told);
            if (path != source) File.Delete(path);
            path = next;
            if (told == null) return;
            foreach (var edit in settings ?? new())
                filled.AddRange(told.Headings.Where(h => h.sheet.Equals(edit.SourceName, StringComparison.OrdinalIgnoreCase))
                    .Select(h => new FilledColumn(settings.IndexOf(edit), h.col - 1, h.row - 1, 1, Heading: h.name)));
            if (step != null) filled.AddRange(told.Rows(settings.FindIndex(e => e.SourceName == sheet), step));
        }
        foreach (var edit in settings ?? new()) {
            if (edit.Shifts == null) continue;
            groups.RemoveAll(g => g.Name == edit.Name);
            if (edit.SourceName == null) continue;
            foreach (var step in edit.Shifts) step.Check();
            if (edit.Shifts.All(s => s.Kind == "insertColumns")) {
                if (edit.Shifts.Count > 0) groups.Add(new(edit.Name, edit.Shifts.Select(s => new Insert(s.Col, s.Width)).ToList()));
            } else for (int i = 0; i < edit.Shifts.Count; i++) {
                var step = edit.Shifts[i];
                // The page has marked what the earlier steps gave, as each was made.
                var told = filled != null && i == edit.Shifts.Count - 1 ? new TableGifts() : null;
                if (step.Kind == "insertColumns") Write(new() { new(edit.SourceName, new() { new(step.Col, step.Width) }) }, applied: i + 1, told: told);
                else Write(new(), sheet: edit.SourceName, step: step, told: told);
            }
        }
        if (tabs || groups.Count != 0) Write(groups, tabs ? settings : null, told: filled != null ? new() : null);
        lost = anyLost;
        return path;
    }

    // As in Excel, a width, format or hidden state that reaches the last column goes on reaching it.
    static void ShiftColumnStyles(XElement cols, Shift step) {
        if (step.Vertical || !step.Whole) return;
        foreach (var col in cols.Elements(S + "col").ToList()) {
            if (step.Follow((int)col.Attribute("min"), (int)col.Attribute("max"), true) is not (int first, int last)) { col.Remove(); continue; }
            col.SetAttributeValue("min", first);
            col.SetAttributeValue("max", last);
        }
    }

    // Up/down within a band may move a cell a million rows without moving its
    // neighbours. Read those columns from a second cursor on the original XML
    // and merge two sorted sparse row streams. Memory is bounded by row width.
    static void ShiftData(ZipArchiveEntry entry, XmlReader reader, XmlWriter writer, string sheet, ColumnReferences refs,
                          Dictionary<string,(string text,int row,int col)> shared, Shift step, NewCells fresh) {
        bool band = step.Vertical && !step.Whole;
        IEnumerable<(int index, XElement row)> Rows(XmlReader cursor, bool moving) {
            int index = 0;
            using var data = cursor.ReadSubtree();
            while (data.ReadToFollowing("row", MainNs)) {
                using var rowReader = data.ReadSubtree();
                var row = XElement.Load(rowReader, LoadOptions.PreserveWhitespace);
                index = (int?)row.Attribute("r") ?? index + 1;
                int next = step.Vertical && step.Whole ? step.Move(index) : index;
                row.SetAttributeValue("r", next);
                row.Attribute("spans")?.Remove();
                int col = 0;
                foreach (var cell in row.Elements(S + "c").ToList()) {
                    col = cell.Attribute("r") == null ? col + 1 : ParseAddress((string)cell.Attribute("r")).col;
                    if (band && moving != (index >= step.Start && step.InBand(col))) { cell.Remove(); continue; }
                    if (moving) next = step.Move(index);
                    int dest = !step.Vertical && step.InBand(index) ? step.Move(col) : col;
                    if (next == 0 || dest == 0) {
                        // The results of an array formula or data table can go only all together.
                        if ((string)cell.Element(S + "f")?.Attribute("ref") is string results && (string)cell.Element(S + "f").Attribute("t") != "shared")
                            step.Intact(results, "an array formula or data table");
                        cell.Remove(); continue;
                    }
                    cell.SetAttributeValue("r", ColumnName(dest) + next.ToString(CultureInfo.InvariantCulture));
                    MoveCellFormula(cell, index, col, sheet, refs, shared);
                }
                if (next == 0) continue;
                if (moving) {
                    if (!row.Elements(S + "c").Any()) continue;
                    row = new XElement(S + "row", new XAttribute("r", next), row.Elements(S + "c"));
                }
                fresh?.Beside(row, next);
                AdjustFeaturesInRow(row, sheet, refs);
                yield return (next, row);
            }
        }
        using var stream = band ? entry.Open() : null;
        using var second = band ? XmlReader.Create(stream) : null;
        if (band && !second.ReadToFollowing("sheetData", MainNs)) throw new Exception("Cannot read the worksheet.");
        using var moved = (fresh?.Rows() ?? Enumerable.Empty<(int index, XElement row)>()).Concat(band ? Rows(second, true) : Enumerable.Empty<(int index, XElement row)>()).GetEnumerator();
        bool pending = moved.MoveNext();
        writer.WriteStartElement(reader.Prefix, "sheetData", MainNs);
        writer.WriteAttributes(reader, false);
        foreach (var (index, row) in Rows(reader, false)) {
            while (pending && moved.Current.index < index) {
                moved.Current.row.WriteTo(writer);
                pending = moved.MoveNext();
            }
            if (pending && moved.Current.index == index) {
                var cells = row.Elements(S + "c").Concat(moved.Current.row.Elements(S + "c"))
                    .OrderBy(c => ParseAddress((string)c.Attribute("r")).col).ToList();
                row.Elements(S + "c").Remove();
                row.AddFirst(cells);
                pending = moved.MoveNext();
            }
            row.WriteTo(writer);
        }
        while (pending) { moved.Current.row.WriteTo(writer); pending = moved.MoveNext(); }
        writer.WriteEndElement();
    }
}
