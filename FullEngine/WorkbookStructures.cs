using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;

public static partial class WorkbookIO {
    static readonly XNamespace Xm = "http://schemas.microsoft.com/office/excel/2006/main";
    static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    static readonly XNamespace Vml = "urn:schemas-microsoft-com:vml";
    static readonly XNamespace VmlExcel = "urn:schemas-microsoft-com:office:excel";
    static bool IsExcelExtension(XNamespace ns) => ns.NamespaceName.StartsWith("http://schemas.microsoft.com/office/spreadsheetml/", StringComparison.Ordinal);
    static bool XmlFlag(XElement element, string name) => (string)element.Attribute(name) is "1" or "true";
    static string RelationsPart(string owner) {
        int slash = owner.LastIndexOf('/');
        return owner.Substring(0,slash+1)+"_rels/"+owner.Substring(slash+1)+".rels";
    }
    static IEnumerable<(string type, string part)> PartRelations(ZipArchive zip, string owner) => PartLinks(zip,owner).Select(l=>(l.type,l.part));
    static IEnumerable<(string id, string type, string part)> PartLinks(ZipArchive zip, string owner) {
        string path = RelationsPart(owner);
        if (Entry(zip,path) == null) yield break;
        foreach (var rel in ReadXml(zip,path).Root.Elements(PackageRel+"Relationship")) {
            if ((string)rel.Attribute("TargetMode") == "External") continue;
            yield return ((string)rel.Attribute("Id"), (string)rel.Attribute("Type") ?? "", Uri.UnescapeDataString(new Uri(new Uri("http://package/"+owner),(string)rel.Attribute("Target")).AbsolutePath.TrimStart('/')));
        }
    }

    // Every part that can be reached from this one, itself included.
    static HashSet<string> PartsUsedBy(ZipArchive zip, string owner, ICollection<string> without = null) {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var next = new Stack<string>(new[] { owner });
        while (next.TryPop(out var part)) {
            if (without?.Contains(part) == true || !found.Add(part)) continue;
            foreach (var (_, target) in PartRelations(zip,part)) next.Push(target);
        }
        return found;
    }

    static void AdjustPivotSources(ZipArchive zip, Dictionary<string,XDocument> changed, ColumnReferences refs) {
        foreach (var (_, part) in PartRelations(zip,"xl/workbook.xml").Where(r=>r.type.EndsWith("/pivotCacheDefinition"))) {
            // Records are deliberately streamed/copied, never loaded: their field order
            // and the referencing pivot/slicer IDs belong to the existing cache snapshot.
            var cache = ReadXml(zip,part);
            foreach (var source in cache.Descendants().Where(e=>e.Name == S+"worksheetSource" || e.Name == S+"rangeSet")) {
                if (source.Attribute(Rel+"id") != null) continue; // an external workbook
                string sheet = (string)source.Attribute("sheet");
                if (sheet != null) source.SetAttributeValue("sheet", refs.Destination(sheet));
                if (sheet != null && source.Attribute("ref") is XAttribute range) {
                    range.Value = refs.Range(range.Value,sheet);
                    if (range.Value == "") throw new Exception("A PivotTable takes its data from these cells. Change its source in Excel first.");
                }
            }
            changed[part] = cache;
        }
    }

    static void AdjustConnectionParameters(ZipArchive zip, Dictionary<string,XDocument> changed, ColumnReferences refs) {
        foreach (var (_,part) in PartRelations(zip,"xl/workbook.xml").Where(r=>r.type.EndsWith("/connections"))) {
            var connections = ReadXml(zip,part); bool edited = false;
            foreach (var parameter in connections.Descendants(S+"parameter")) {
                if ((string)parameter.Attribute("parameterType") != "cell" || parameter.Attribute("cell") is not XAttribute cell) continue;
                string moved = refs.Formula(cell.Value,null);
                if (moved != cell.Value) { cell.Value = moved; edited = true; }
            }
            // Credentials, SQL and external connection strings are opaque payloads.
            if (edited) changed[part] = connections;
        }
    }

    static long AvailableFieldId(HashSet<long> used, long candidate) {
        if (candidate < 1 || candidate > uint.MaxValue) candidate = 1;
        while (used.Contains(candidate)) candidate = candidate == uint.MaxValue ? 1 : candidate+1;
        return candidate;
    }

    static void ExpandTable(ZipArchive zip, string part, XDocument table, string sheet, ColumnReferences refs,
        Dictionary<string,SortedDictionary<int,List<XElement>>> headers, List<SheetData> patches, Dictionary<string,XDocument> changed,
        WorksheetEdit pending, int applied) {
        var root = table.Root;
        string range = (string)root.Attribute("ref");
        var ends = range.Split(':'); var (row, first) = ParseAddress(ends[0]); var (_, last) = ParseAddress(ends[^1]);
        var columns = root.Element(S+"tableColumns");
        if (columns == null || columns.Elements(S+"tableColumn").Count() != last-first+1) throw new Exception("An Excel table has inconsistent column definitions. Repair the workbook in Excel before inserting columns.");
        var fields = columns.Elements(S+"tableColumn").ToList();
        var added = new HashSet<XElement>();
        var fieldIds = fields.Select(f=>(long)f.Attribute("id")).ToHashSet();
        long nextId = fieldIds.Max()+1;
        var insertions = refs.For(sheet); var latest = new HashSet<XElement>();
        foreach (var ins in insertions) {
            if (ins.Col < first) { first+=ins.Count; last+=ins.Count; }
            else if (ins.Col < last) {
                int at = ins.Col-first+1;
                for (int i=0;i<ins.Count;i++) {
                    nextId = AvailableFieldId(fieldIds,nextId); fieldIds.Add(nextId);
                    var field = new XElement(S+"tableColumn",new XAttribute("id",nextId++));
                    // Differential formats describe the column, independently of its ID.
                    foreach (var a in fields[Math.Max(0,at-1)].Attributes().Where(a=>a.Name.LocalName is "headerRowDxfId" or "dataDxfId" or "totalsRowDxfId" or "headerRowCellStyle" or "dataCellStyle" or "totalsRowCellStyle")) field.Add(new XAttribute(a));
                    fields.Insert(at+i,field); added.Add(field);
                    if (ReferenceEquals(ins,insertions[^1])) latest.Add(field);
                }
                last+=ins.Count;
            }
        }
        if (added.Count == 0) return;
        if (last > MaxCols) throw new Exception("An Excel table would move beyond Excel's last column (XFD).");
        var used = new HashSet<string>(fields.Where(f=>!added.Contains(f)).Select(f=>(string)f.Attribute("name")),StringComparer.OrdinalIgnoreCase);
        var data = patches?.FirstOrDefault(p=>p.Name.Equals(pending?.Name ?? refs.Destination(sheet),StringComparison.OrdinalIgnoreCase));
        bool hasHeaders = (int?)root.Attribute("headerRowCount") != 0;
        // The columns of the latest insertion are named last: the page has the names of the earlier ones.
        foreach (int i in Enumerable.Range(0,fields.Count).Where(i=>added.Contains(fields[i])).OrderBy(i=>latest.Contains(fields[i]))) {
            var field = fields[i];
            int col = first+i;
            // Cell patches are in final coordinates, whereas a mixed sequence
            // expands this table in an intermediate workbook. Read (and de-dup)
            // only the patch belonging to the new header after later shifts.
            int patchRow = row, patchCol = col;
            for (int j = applied; j < (pending?.Shifts?.Count ?? 0); j++) {
                var step = pending.Shifts[j];
                if (step.Vertical && step.InBand(patchCol)) patchRow = step.Move(patchRow);
                if (!step.Vertical && step.InBand(patchRow)) patchCol = step.Move(patchCol);
                if (patchRow == 0 || patchCol == 0) { patchCol = 0; break; }     // a later step deletes this column again
            }
            ColumnData edit = data?.Columns.GetValueOrDefault(patchCol-1);
            int at = edit?.Rows.IndexOf(patchRow-1) ?? -1;
            string requested = hasHeaders && at >= 0 ? edit.TextAt(at) : null;
            string name = requested;
            if (string.IsNullOrWhiteSpace(name)) { int number = 1; while (used.Contains("Column"+number)) number++; name = "Column"+number; }     // as Excel names it
            if (name.Length > 255) name = name.Substring(0,255);
            string stem = name; for (int suffix=2; !used.Add(name); suffix++) {
                string tail = suffix.ToString(CultureInfo.InvariantCulture);
                name = stem.Substring(0,Math.Min(stem.Length,255-tail.Length))+tail;
            }
            field.SetAttributeValue("name",Escape(name));
            if (!hasHeaders) continue;
            if (latest.Contains(field)) refs.Told?.Headings.Add((sheet,row,col,name));
            if (!headers.TryGetValue(sheet,out var rows)) headers[sheet] = rows = new();
            if (!rows.TryGetValue(row,out var cells)) rows[row] = cells = new();
            cells.Add(new XElement(S+"c",new XAttribute("r",ColumnName(col)+row),new XAttribute("t","inlineStr"),new XElement(S+"is",new XElement(S+"t",Escape(name)))));
            // Excel table headings must be unique strings, even when the supplied
            // output heading is empty, numeric or duplicates another table column.
            if (at >= 0) {
                edit.Kinds[at] = 2;
                int textIndex = edit.Texts.FindIndex(t=>t.Key==at);
                if (textIndex>=0) edit.Texts[textIndex] = new(at,name);
                else { edit.Texts.Add(new(at,name)); edit.Texts.Sort((a,b)=>a.Key.CompareTo(b.Key)); }
            }
        }
        columns.ReplaceNodes(fields); columns.SetAttributeValue("count",fields.Count);
        foreach (var (type,target) in PartRelations(zip,part).Where(r=>r.type.EndsWith("/queryTable"))) {
            var query = ReadXml(zip,target);
            var refresh = query.Root.Element(S+"queryTableRefresh");
            var queryFields = refresh?.Element(S+"queryTableFields");
            if (queryFields == null) throw new Exception("A connected Excel table has no query field definitions. Repair it in Excel before inserting columns.");
            var queryIds = queryFields.Elements(S+"queryTableField").Select(f=>(long)f.Attribute("id")).ToHashSet();
            long nextQueryId = Math.Max((long?)refresh.Attribute("nextId") ?? 1,queryIds.DefaultIfEmpty(0).Max()+1);
            foreach (var field in fields.Where(added.Contains)) {
                long id = AvailableFieldId(queryIds,nextQueryId); queryIds.Add(id); nextQueryId = id+1;
                field.SetAttributeValue("queryTableFieldId",id);
                queryFields.Add(new XElement(S+"queryTableField",new XAttribute("id",id),new XAttribute("name",(string)field.Attribute("name")),new XAttribute("tableColumnId",(string)field.Attribute("id")),new XAttribute("dataBound","0")));
            }
            // Preserve the visible field order, including unbound inserted fields.
            var order = fields.Select((f,i)=>(id:(string)f.Attribute("id"),i)).ToDictionary(x=>x.id,x=>x.i);
            queryFields.ReplaceNodes(queryFields.Elements(S+"queryTableField").OrderBy(f=>order.GetValueOrDefault((string)f.Attribute("tableColumnId") ?? "",int.MaxValue)).ToList());
            queryFields.SetAttributeValue("count",queryFields.Elements(S+"queryTableField").Count());
            refresh.SetAttributeValue("preserveSortFilterLayout","1");
            AdjustFeatures(query.Root,sheet,refs);
            refresh.SetAttributeValue("nextId",AvailableFieldId(queryIds,nextQueryId));
            changed[target] = query;
        }
    }

    // As in Excel, a new column takes the look and the width of the column on its left, and is never hidden. Unlike Excel, which
    // shows at once that 45 typed beside a column of dates has become 14 February 1900, it takes no number format.
    static List<XElement> InsertedCellStyles(XElement row, string sheet, ColumnReferences refs, int rowNumber) {
        if (refs.For(sheet).Count == 0) return new();
        var styles = new Dictionary<int,string>(); var inserted = new HashSet<int>();
        int column = 0;
        foreach (var cell in row.Elements(S+"c")) {
            column = cell.Attribute("r") == null ? column+1 : ParseAddress((string)cell.Attribute("r")).col;
            if (cell.Attribute("s") is XAttribute style) styles[column] = style.Value;
        }
        foreach (var ins in refs.For(sheet)) {
            string style = refs.Styles?.WithoutNumberFormat(styles.GetValueOrDefault(ins.Col));     // columns count from 1, so none is left of the first
            styles = styles.ToDictionary(p=>p.Key>ins.Col ? p.Key+ins.Count : p.Key,p=>p.Value);
            inserted = inserted.Select(c=>c>ins.Col ? c+ins.Count : c).ToHashSet();
            if (style != null && style != "0") for (int i=1;i<=ins.Count;i++) { styles[ins.Col+i] = style; inserted.Add(ins.Col+i); }
        }
        if (inserted.Any(c=>c>MaxCols)) throw new Exception("Inserted formatting would move beyond Excel's last column (XFD).");
        return inserted.OrderBy(c=>c).Select(c=>new XElement(S+"c",new XAttribute("r",ColumnName(c)+rowNumber),new XAttribute("s",styles[c]))).ToList();
    }
    static void MergeRowCells(XElement row, IEnumerable<XElement> additions) {
        foreach (var cell in additions) {
            int col = ParseAddress((string)cell.Attribute("r")).col;
            var existing = row.Elements(S+"c").ToList();
            var same = existing.FirstOrDefault(c=>ParseAddress((string)c.Attribute("r")).col == col);
            if (same != null) { if (same.Attribute("s") is XAttribute style) cell.SetAttributeValue("s",style.Value); same.ReplaceWith(cell); continue; }
            var before = existing.FirstOrDefault(c=>ParseAddress((string)c.Attribute("r")).col > col);
            if (before != null) before.AddBeforeSelf(cell);
            else if (existing.Count>0) existing[^1].AddAfterSelf(cell);
            else row.AddFirst(cell);
        }
    }
    static void InsertColumnStyles(XElement columns, string sheet, ColumnReferences refs) {
        foreach (var ins in refs.For(sheet)) {
            var definitions = columns.Elements(S+"col").ToList();
            var previous = definitions.FirstOrDefault(c=>(int)c.Attribute("min")<=ins.Col && (int)c.Attribute("max")>=ins.Col);
            var added = previous == null ? null : new XElement(previous);
            added?.SetAttributeValue("hidden",null);
            if ((double?)added?.Attribute("width") == 0) { added.SetAttributeValue("width",null); added.SetAttributeValue("customWidth",null); }
            foreach (var c in definitions) {
                int min = (int)c.Attribute("min"), max = (int)c.Attribute("max");
                if (min>ins.Col) min+=ins.Count;
                if (max>ins.Col) max+=ins.Count;
                if (min>MaxCols) { c.Remove(); continue; }
                c.SetAttributeValue("min",min); c.SetAttributeValue("max",Math.Min(max,MaxCols));
            }
            if (added != null && !columns.Elements(S+"col").Any(c=>(int)c.Attribute("min")<=ins.Col+1 && (int)c.Attribute("max")>=ins.Col+1)) {
                added.SetAttributeValue("min",ins.Col+1); added.SetAttributeValue("max",ins.Col+ins.Count); columns.Add(added);
            }
            columns.ReplaceNodes(columns.Elements(S+"col").OrderBy(c=>(int)c.Attribute("min")).ToList());
        }
    }

    static void WriteMissingHeaderRows(XmlWriter writer, SortedDictionary<int,List<XElement>> headers, int before) {
        if (headers == null) return;
        foreach (int row in headers.Keys.TakeWhile(r=>r<before).ToList()) {
            var element = new XElement(S+"row",new XAttribute("r",row));
            AddTableHeaders(element,row,headers); element.WriteTo(writer);
        }
    }
    static void AddTableHeaders(XElement row, int number, SortedDictionary<int,List<XElement>> headers) {
        if (headers == null || !headers.Remove(number,out var cells)) return;
        MergeRowCells(row,cells);
    }
    static void AdjustFeaturesInRow(XElement row, string sheet, ColumnReferences refs) {
        // Row and cell extension payloads can contain xm references too. The cell r
        // and f have already been moved; never adjust them twice.
        foreach (var extension in row.Descendants(S+"extLst").Where(e=>!e.Ancestors(S+"extLst").Any()).ToList()) if (!AdjustFeatures(extension,sheet,refs)) extension.Remove();
    }

    static void AdjustVml(XDocument drawing, string sheet, ColumnReferences refs) {
        foreach (var data in drawing.Descendants(VmlExcel+"ClientData").ToList()) {
            var step = refs.Step(sheet);
            int offset = 0;
            bool note = (string)data.Attribute("ObjectType") == "Note" && data.Element(VmlExcel+"Row") != null && data.Element(VmlExcel+"Column") != null;
            // A comment goes with its cell.
            if (note && step?.Deletes((int)data.Element(VmlExcel+"Row") + 1, (int)data.Element(VmlExcel+"Column") + 1) == true) { data.Parent.Remove(); continue; }
            if (step is { Whole:false }) {
                // The VML callout may span other cells. Its owner is exactly
                // the row and column also identified in the comments part.
                var r = data.Element(VmlExcel+"Row");
                var c = data.Element(VmlExcel+"Column");
                if (!note)
                    throw new Exception("A partial shift on a sheet with drawings must be made in Excel.");
                if (step.InBand((int)(step.Vertical ? c : r) + 1)) {
                    var axis = step.Vertical ? r : c;
                    int before = (int)axis + 1;
                    offset = step.Near(before) - before;
                    axis.Value = (before + offset - 1).ToString(CultureInfo.InvariantCulture);
                }
            } else {
                if (step is { Vertical:true } && data.Element(VmlExcel+"Row") is XElement row) row.Value = (step.Near((int)row+1)-1).ToString(CultureInfo.InvariantCulture);
                if (data.Element(VmlExcel+"Column") is XElement column) column.Value = (refs.Near(sheet,(int)column+1)-1).ToString(CultureInfo.InvariantCulture);
            }
            foreach (var formula in data.Elements().Where(e=>e.Name.LocalName is "FmlaLink" or "FmlaRange" or "FmlaTxbx" or "FmlaPict" or "FmlaGroup")) formula.Value = refs.Formula(formula.Value,sheet);
            if (data.Element(VmlExcel+"Anchor") is not XElement anchor) continue;
            var coordinates = anchor.Value.Split(',').Select(x=>int.Parse(x.Trim(),CultureInfo.InvariantCulture)).ToArray();
            if (coordinates.Length != 8 || coordinates.Any(n=>n<0) || coordinates[0]>=MaxCols || coordinates[4]>=MaxCols || coordinates[4]<coordinates[0]) throw new Exception("An Excel object has an invalid anchor. Repair it in Excel before inserting columns.");
            bool Flag(string name) { var e = data.Element(VmlExcel+name); return e != null && e.Value.Trim() is "" or "True" or "true" or "1" or "t"; }
            int start = coordinates[0], end = coordinates[4];
            if (Flag("MoveWithCells") || Flag("SizeWithCells")) {
                if (step is { Whole:false }) {
                    int axis = step.Vertical ? 2 : 0;
                    if (coordinates[axis+4] >= step.Edge || coordinates[axis] > coordinates[axis+4])
                        throw new Exception("An Excel note has an invalid anchor. Repair it in Excel first.");
                    offset = Math.Clamp(offset, -coordinates[axis], step.Edge - coordinates[axis+4] - 1);
                    coordinates[axis] += offset;
                    coordinates[axis+4] += offset;
                    anchor.Value = string.Join(", ", coordinates);
                    continue;
                }
                if (step is { Vertical:true }) {
                    int firstRow = coordinates[2];
                    if (!note && Flag("SizeWithCells") && step.Covers(firstRow + 1, coordinates[6] + 1)) throw new Exception(ObjectInTheWay);
                    coordinates[2] = step.Near(firstRow + 1) - 1;
                    // The box of a comment keeps its size when rows are deleted.
                    coordinates[6] = Flag("SizeWithCells") && (step.Insert || !note) ? step.Near(coordinates[6] + 1) - 1 : coordinates[6] + coordinates[2] - firstRow;
                    if (coordinates[6] >= MaxRows) throw new Exception("An Excel object would move beyond Excel's last row.");
                }
                bool across = step is { Vertical:false };
                if (across && !note && Flag("SizeWithCells") && step.Covers(start + 1, end + 1)) throw new Exception(ObjectInTheWay);
                coordinates[0] = refs.Near(sheet,start+1)-1;
                coordinates[4] = Flag("SizeWithCells") && !(across && !step.Insert && note) ? refs.Near(sheet,end+1)-1 : end+coordinates[0]-start;
            }
            if (coordinates[4]>=MaxCols) throw new Exception("An Excel object would move beyond Excel's last column (XFD).");
            anchor.Value = string.Join(", ",coordinates);
        }
        // VML groups use a local coordinate system. Moving the outer ClientData
        // anchor carries the nested shapes without rewriting their local geometry.
    }

    // The Mac's worksheet does not show these, so nobody would see one go.
    const string ObjectInTheWay = "A chart, picture or control lies in these cells. Move or delete it in Excel first.";
    static void AdjustDrawing(XElement root, string sheet, ColumnReferences refs) {
        foreach (var anchor in root.DescendantsAndSelf().Where(e=>e.Name == Xdr+"oneCellAnchor" || e.Name == Xdr+"twoCellAnchor" || e.Name.LocalName == "anchor" && (e.Name.Namespace == S || IsExcelExtension(e.Name.Namespace))).ToList()) {
            string behavior = (string)anchor.Attribute("editAs");
            if (behavior == "absolute") continue;
            var columns = anchor.Descendants().Where(e=>e.Name.LocalName == "col" && (e.Name.Namespace == Xdr || e.Name.Namespace == S || IsExcelExtension(e.Name.Namespace))).ToList();
            bool control = anchor.Name.LocalName == "anchor";
            if (control && !XmlFlag(anchor,"moveWithCells") && !XmlFlag(anchor,"sizeWithCells")) continue;
            bool preserveWidth = behavior == "oneCell" || control && !XmlFlag(anchor,"sizeWithCells");
            if (refs.Step(sheet) is Shift step) {
                if (!step.Whole) throw new Exception("A partial shift on a sheet with drawings must be made in Excel.");
                if (step.Vertical) {
                    var rows = anchor.Descendants().Where(e => e.Name.LocalName == "row" && (e.Name.Namespace == Xdr || e.Name.Namespace == S || IsExcelExtension(e.Name.Namespace))).ToList();
                    int offset = rows.Count == 0 ? 0 : step.Near((int)rows[0]+1)-1-(int)rows[0];
                    if (!preserveWidth && rows.Count > 1 && step.Covers((int)rows[0]+1, (int)rows[1]+1)) throw new Exception(ObjectInTheWay);
                    foreach (var row in rows) {
                        int moved = preserveWidth ? (int)row+offset : step.Near((int)row+1)-1;
                        if (!preserveWidth && step.Covers((int)row+1, (int)row+1)) StartOfCell(row, "rowOff");
                        if (moved >= MaxRows) throw new Exception("An Excel drawing would move beyond Excel's last row.");
                        row.Value = moved.ToString(CultureInfo.InvariantCulture);
                    }
                }
            }
            int delta = columns.Count == 0 ? 0 : refs.Near(sheet,(int)columns[0]+1)-1-(int)columns[0];
            var across = refs.Step(sheet) is { Vertical:false } cut ? cut : null;
            if (across != null && !preserveWidth && columns.Count > 1 && across.Covers((int)columns[0]+1, (int)columns[1]+1)) throw new Exception(ObjectInTheWay);
            foreach (var col in columns) {
                int moved = preserveWidth ? (int)col+delta : refs.Near(sheet,(int)col+1)-1;
                if (across != null && !preserveWidth && across.Covers((int)col+1, (int)col+1)) StartOfCell(col, "colOff");
                if (moved>=MaxCols) throw new Exception("An Excel drawing would move beyond Excel's last column (XFD).");
                col.Value = moved.ToString(CultureInfo.InvariantCulture);
            }
        }

    }

    // An edge in a deleted row or column moves to the start of the one that takes its place.
    static void StartOfCell(XElement marker, string offset) =>
        marker.ElementsAfterSelf().FirstOrDefault(e=>e.Name.LocalName == offset)?.SetValue("0");

    static bool NeedsExcelCalculation(string path) {
        // ClosedXML cannot interpret every Excel extension or control. These packages
        // use the lossless streaming patcher regardless of size; Excel recalculates them.
        // (A link to another workbook is not one of them: a formula that reads it fails
        // ClosedXML's evaluation, which sends the save to streaming, and a link no formula
        // reads does no harm.)
        using var zip = ZipFile.OpenRead(path);
        // Broken, external or deleted model names must remain inert. ClosedXML attempts
        // to parse even unused defined names and can reject an unrelated worksheet edit.
        if (zip.Entries.Any(GraphCandidate)) return true;
        var worksheets = new Package(zip, true).Sheets.Select(s => s.Entry).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries) {
            string name = entry.FullName.ToLowerInvariant();
            if (name.StartsWith("xl/pivot") || name.StartsWith("xl/slicer") || name.StartsWith("xl/querytables/") || name.StartsWith("xl/ctrlprops/") || name.StartsWith("xl/activex/") || name.StartsWith("xl/threadedcomments/") || name is "xl/metadata.xml" or "xl/connections.xml") return true;
            if (!worksheets.Contains(entry.FullName)) continue;
            ReadFormulaResultRegions(entry, out var requiresExcel);
            if (requiresExcel) return true;
        }
        return false;
    }
}
