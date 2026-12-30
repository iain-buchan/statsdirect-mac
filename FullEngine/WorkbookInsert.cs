using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ClosedXML.Parser;

public static partial class WorkbookIO {
    // Structural edits are applied to the original package before value patches. Rows are
    // streamed, so moving a million-row column does not need a million-cell edit list or
    // a ClosedXML workbook in memory. Unrelated package parts and style IDs stay intact.
    static object ValidateInsertions(Request request) {
        if (string.IsNullOrEmpty(request.Id) || dataCopies.ContainsKey(request.Id)) return new { ok = true };
        if (!originals.TryGetValue(request.Id, out var original)) throw new Exception("The source workbook is no longer open.");
        var path = Path.Combine(Path.GetTempPath(), "StatsDirect-insert-" + Guid.NewGuid().ToString("N"));
        var edits = request.WorksheetEdits;
        bool tabs = TabsChanged(original.names, edits);
        CheckFilters(edits,original.filters);
        var inserts = request.Inserts ?? new();
        if (edits != null) CheckWorksheetLocks(original.locks, edits.Select(e => new SheetData { Name = e.Name }).ToList(), edits, inserts);
        if (!tabs && inserts.Count == 0 && edits?.Any(e => e.Shifts?.Count > 0) != true) return new { ok = true };
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var filled = new List<FilledColumn>();
        try { TransformWorkbook(original.path, path, edits, tabs, inserts, null, false, out _, filled); return new { ok = true, filled }; }
        finally { Directory.Delete(path, recursive: true); }
    }

    sealed class ColumnReferences : FormulaCopy {
        readonly Dictionary<string, List<Insert>> shifts;
        readonly List<string> sheetOrder;
        readonly Dictionary<string,string> destinations;
        public string Destination(string sheet) {
            if (destinations == null || sheet == null) return sheet;
            if (destinations.TryGetValue(sheet, out var next)) return next;
            if (sheetOrder.Contains(sheet, StringComparer.OrdinalIgnoreCase))
                throw new Exception($"A PivotTable takes its data from worksheet '{sheet}'. Change its source in Excel before deleting the worksheet.");
            return sheet;
        }
        // As in Excel, a reference to deleted cells, or to a deleted worksheet or table, becomes #REF!.
        const string Missing = "#REF!";
        public bool Lost { get; set; }
        TransformedSymbol Gone(ModContext ctx, SymbolRange range) { Lost = true; return TransformedSymbol.ToText(ctx.Formula, range, Missing); }
        public HashSet<string> DeletedTables { get; } = new(StringComparer.OrdinalIgnoreCase);
        // The Excel tables of the worksheet whose rows or columns are shifted.
        public List<ShiftedTable> Tables { get; init; } = new();
        ShiftedTable columnTable;
        // The formula of a calculated column, which is written for the first data row of its table.
        public string ColumnFormula(string text, string sheet, int row, ShiftedTable table) {
            columnTable = table;
            try { return Formula(text, sheet, row); } finally { columnTable = null; }
        }
        // Results hold: no cell changes its value or its place. Values on a new worksheet can reach a formula only by INDIRECT or a run of worksheets.
        public bool Hold { get; init; }
        public bool NewValues { get; init; }
        public CellStyles Styles { get; init; }     // where cells are inserted
        public TableGifts Told { get; init; }       // where the page asks what Excel tables give new cells
        bool AnyDeleted => destinations != null && sheetOrder.Any(Deleted);
        public bool MayFollow(string formula) => (NewValues || AnyDeleted) && formula.Contains("INDIRECT(", StringComparison.OrdinalIgnoreCase);
        public bool Deleted(string sheet) => destinations != null && sheet != null && !destinations.ContainsKey(sheet);
        readonly string shiftSheet;
        readonly Shift shift;
        readonly List<WorksheetEdit> settings;
        public Shift Step(string sheet) => string.Equals(sheet, shiftSheet, StringComparison.OrdinalIgnoreCase) ? shift : null;
        public Shift Moving => shift;
        // The edits of one worksheet, in order: a single shift, or the insertions of columns that are written together.
        readonly Dictionary<string, Shift[]> steps = new(StringComparer.OrdinalIgnoreCase);
        Shift[] Steps(string sheet) => steps.GetValueOrDefault(sheet ?? "") ?? Array.Empty<Shift>();
        // A batched column write can cut the same rule more than once.
        // Evaluate each cut in its own coordinates, then apply tab changes.
        public IEnumerable<ColumnReferences> RuleEdits() {
            if (shift != null) { yield return new ColumnReferences(new(),sheetOrder,null,shiftSheet,shift,null) { RuleFormula=true, Tables=Tables }; yield break; }
            foreach (var (sheet,inserts) in steps)
                foreach (var insert in inserts)
                    yield return new ColumnReferences(new(),sheetOrder,null,sheet,insert,null) { RuleFormula=true };
            if (destinations != null) {
                var tabs = new ColumnReferences(new(),sheetOrder,settings,null,null,settings);
                tabs.DeletedTables.UnionWith(DeletedTables);
                yield return tabs;
            }
        }

        public bool Moves(string sheet) => Step(sheet) != null || For(sheet).Count > 0;
        public bool AnyMoves => shift != null || shifts.Values.Any(v => v.Count > 0);
        public bool ExplicitFilterChange(string sheet) => settings?.Any(e => e.SourceName == sheet && e.FilterChanged) == true;
        public bool ExplicitLockChange(string sheet) => settings?.Any(e => e.SourceName == sheet && e.Locked != null) == true;
        public ColumnReferences(List<SheetInserts> inserts, List<string> sheets, List<WorksheetEdit> tabs,
                                string shiftSheet, Shift shift, List<WorksheetEdit> settings) {
            this.shiftSheet = shiftSheet; this.shift = shift; this.settings = settings;
            destinations = tabs?.Where(e => e.SourceName != null).ToDictionary(e => e.SourceName, e => e.Name, StringComparer.OrdinalIgnoreCase);
            shifts = new(StringComparer.OrdinalIgnoreCase); sheetOrder = sheets;
            if (shift != null) steps.Add(shiftSheet, new[] { shift });
            foreach (var sheet in inserts) {
                if (!sheets.Contains(sheet.Name, StringComparer.OrdinalIgnoreCase) || shifts.ContainsKey(sheet.Name)) throw new Exception("Invalid worksheet in the column insertion request.");
                foreach (var ins in sheet.Inserts ?? new())
                    if (ins.Col < 0 || ins.Count < 1 || ins.Col >= MaxCols || ins.Count > MaxCols - ins.Col) throw new Exception("Invalid column insertion.");
                shifts.Add(sheet.Name, sheet.Inserts ?? new());
                steps.Add(sheet.Name, For(sheet.Name).Select(i => new Shift("insertColumns", i.Col, 0, i.Count, 1)).ToArray());
            }
        }
        public List<Insert> For(string sheet) => shifts.TryGetValue(sheet ?? "", out var result) ? result : new();
        public int Column(string sheet, int col, bool clip = false) {
            foreach (var ins in For(sheet)) if (col > ins.Col) col = checked(col + ins.Count);
            if (col > MaxCols && !clip) throw new Exception($"Inserting columns in '{sheet}' would move cells or references beyond Excel's last column (XFD).");
            return Math.Min(col, MaxCols);
        }
        public int Near(string sheet, int col) => Step(sheet) is Shift step ? step is { Whole: true, Vertical: false } ? step.Near(col) : col : Column(sheet, col);
        // The cell itself, or the one that takes the place of a deleted cell.
        public string NearCell(string address, string sheet) {
            var (row, col) = ParseAddress(address.Split(' ', ':')[0].Replace("$", ""));
            if (Step(sheet) is Shift step && step.InBand(step.Vertical ? col : row)) {
                if (step.Vertical) row = step.Near(row); else col = step.Near(col);
            }
            return ColumnName(col) + row.ToString(CultureInfo.InvariantCulture);
        }
        ReferenceArea? Area(string sheet, ReferenceArea area) {
            if (shift != null && string.IsNullOrEmpty(sheet)) throw new Exception("A workbook name uses an unqualified reference. Give the name an explicit worksheet in Excel first.");
            if (string.IsNullOrEmpty(sheet) && !area.First.IsRow && AnyMoves) throw new Exception("A workbook name uses an unqualified cell reference. Give that name an explicit worksheet in Excel before inserting columns.");
            if (Tables.Count > 0 && Step(sheet) != null) {
                if (columnTable != null) return columnTable.InColumnFormula(area);
                foreach (var table in Tables) if (table.Stretch(area, ruleArea) is ReferenceArea longer) return longer;
            }
            foreach (var step in Steps(sheet))
                if (step.Transform(area, RuleFormula || ruleArea) is ReferenceArea moved) area = moved; else return null;
            return area;
        }
        // Where a cell of a rule ends up: null when it is deleted, or pushed off the sheet.
        public (int row, int col)? Cell(string sheet, int row, int col) {
            foreach (var step in Steps(sheet)) {
                if (!step.InBand(step.Vertical ? col : row)) continue;
                int at = step.Vertical ? row : col;
                if (step.Follow(at, at, true) is not (int to, _)) return null;
                if (step.Vertical) row = to; else col = to;
            }
            return (row, col);
        }
        // Where a run of whole rows or columns ends up, stretched or shrunk: null when it is deleted, or pushed off the sheet.
        public (int first, int last)? Lines(string sheet, int first, int last, bool rows) {
            foreach (var step in Steps(sheet)) {
                if (!step.Whole || step.Vertical != rows) continue;
                if (step.Follow(first, last, true) is not (int low, int high)) return null;
                (first, last) = (low, high);
            }
            return (first, last);
        }
        public string Formula(string text, string sheet, int row = 1, int col = 1) {
            if (string.IsNullOrWhiteSpace(text)) return text;
            try {
                string named = WithSheetRanges(text), now = Rewrite(named, sheet ?? "", row, col, this);
                return now == named ? text : now;
            }
            catch (ParsingException) { throw Unreadable(sheet); }
        }
        public string WithSheetRanges(string text) => SheetRanges(text, s => sheetOrder.Contains(s, StringComparer.OrdinalIgnoreCase));
        public static Exception Unreadable(string sheet) =>
            new($"A formula or named range in '{sheet ?? "workbook names"}' cannot be safely adjusted. Write the results in a new worksheet, or update that formula in Excel first.");
        // Leaves out the ranges whose cells are deleted: empty when none is left.
        public string Range(string text, string sheet) => string.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Select(r => Formula(r, sheet)).Where(r => r != Missing));
        // A whole row or column inserted just beyond a rule inherits it from
        // above or on the left. This is specific to the rule's covered cells:
        // formulas, named ranges, selections and merged cells must not grow.
        public string RuleRange(string text, string sheet) {
            string Move(string area) {
                string mapped = Formula(area, sheet);
                if (mapped == Missing || FormulaResultRegion(area) is not { } region) return mapped;
                int bottom = region.LastRow + 1, right = region.LastColumn + 1;
                bool extend = false;
                // Each insertion uses the coordinates after the preceding ones.
                foreach (var step in Steps(sheet).Where(s => s.Whole && s.Insert)) {
                    int last = step.Vertical ? bottom : right;
                    extend |= last + 1 == step.Start;
                    if (last + 1 >= step.Start) last = Math.Min(last + step.Size, step.Edge);
                    if (step.Vertical) bottom = last; else right = last;
                }
                return extend ? mapped.Split(':')[0] + ":" + ColumnName(right) + bottom.ToString(CultureInfo.InvariantCulture) : mapped;
            }
            ruleArea = true;
            try { return string.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Select(Move).Where(r => r != Missing)); }
            finally { ruleArea = false; }
        }
        bool ruleArea;
        public bool Intact(string text, string sheet, string feature) {
            if (Step(sheet) is Shift step) return step.Intact(text, feature);
            var pieces = text.Replace("$", "").Split(':');
            var (_, first) = ParseAddress(pieces[0]); var (_, last) = ParseAddress(pieces[^1]);
            foreach (var ins in For(sheet)) {
                if (first <= ins.Col && last > ins.Col) throw new Exception($"Inserting here would split {feature} ({sheet}!{text}). Choose a position outside it or write the results in a new worksheet.");
                if (first > ins.Col) { first += ins.Count; last += ins.Count; }
            }
            return true;
        }
        // Excel's own names (print area, print titles, filter) list the ranges that are left.
        public static string WithoutLost(string text) {
            var parts = new List<string>(); int from = 0; bool quoted = false;
            for (int i = 0; i <= text.Length; i++) {
                if (i < text.Length && text[i] == '\'') quoted = !quoted;
                if (i < text.Length && (quoted || text[i] != ',')) continue;
                parts.Add(text[from..i]); from = i + 1;
            }
            return string.Join(",", parts.Where(p => p.Trim() != Missing));
        }
        // Excel keeps a clipped range a range even when only one cell remains.
        // Do not collapse SUM(Q5:Q5) into SUM(Q5) in the saved rule.
        internal static TransformedSymbol KeepRange(ModContext ctx, SymbolRange range, ReferenceArea area, TransformedSymbol result) {
            string token = ctx.Formula.Substring(range.Start,range.Length);
            if (area.First != area.Second || area.First.IsRow || area.First.IsColumn || token.IndexOf(':',token.LastIndexOf('!')+1) < 0) return result;
            return TransformedSymbol.ToText(ctx.Formula,range,result.AsSpan().ToString()+":"+area.Second.GetDisplayStringA1());
        }
        public override TransformedSymbol Reference(ModContext ctx, SymbolRange range, ReferenceArea reference) {
            if (Area(ctx.Sheet, reference) is not ReferenceArea area) return Gone(ctx, range);
            var moved = base.Reference(ctx, range, area);
            return RuleFormula ? KeepRange(ctx,range,area,moved) : moved;
        }
        public override TransformedSymbol BangReference(ModContext ctx, SymbolRange range, ReferenceArea reference)
            => Area(ctx.Sheet, reference) is ReferenceArea area ? base.BangReference(ctx, range, area) : Gone(ctx, range);
        public bool RuleFormula { get; init; }
        public override TransformedSymbol SheetReference(ModContext ctx, SymbolRange range, string sheet, ReferenceArea reference) {
            if (Deleted(sheet)) return Gone(ctx, range);
            if (Area(sheet, reference) is ReferenceArea area) {
                var moved = base.SheetReference(ctx, range, Destination(sheet), area);
                return RuleFormula ? KeepRange(ctx,range,area,moved) : moved;
            }
            if (!RuleFormula) return Gone(ctx, range);
            Lost = true;
            string token = ctx.Formula.Substring(range.Start,range.Length);
            return TransformedSymbol.ToText(ctx.Formula,range,token[..(token.LastIndexOf('!')+1)] + Missing);
        }
        public override TransformedSymbol SheetName(ModContext ctx, SymbolRange range, string sheet, string name)
            => Deleted(sheet) ? Gone(ctx, range) : base.SheetName(ctx, range, Destination(sheet), name);
        public override TransformedSymbol Name(ModContext ctx, SymbolRange range, string name)
            => DeletedTables.Contains(name) ? Gone(ctx, range) : base.Name(ctx, range, name);
        public override TransformedSymbol StructureReference(ModContext ctx, SymbolRange range, string table, StructuredReferenceArea area, string firstColumn, string lastColumn)
            => DeletedTables.Contains(table) || Tables.Any(t => t.Is(table) && t.Loses(Text(ctx, range), firstColumn, lastColumn)) ? Gone(ctx, range)
                : base.StructureReference(ctx, range, table, area, firstColumn, lastColumn);
        static string Text(ModContext ctx, SymbolRange range) => ctx.Formula.Substring(range.Start, range.Length);
        // Excel saves the name of the table with every such reference. One without it belongs to the table that holds the formula.
        public override TransformedSymbol StructureReference(ModContext ctx, SymbolRange range, StructuredReferenceArea area, string firstColumn, string lastColumn)
            => Step(ctx.Sheet) != null && Tables.Any(t => t.Loses(Text(ctx, range), firstColumn, lastColumn))
                ? throw new Exception($"A formula in '{ctx.Sheet}' reads a table column that would be deleted. Change that formula in Excel first.")
                : base.StructureReference(ctx, range, area, firstColumn, lastColumn);
        public override TransformedSymbol Function(ModContext ctx, SymbolRange range, string sheet, ReadOnlySpan<char> function, IReadOnlyList<TransformedSymbol> arguments)
            => Deleted(sheet) ? Gone(ctx, range) : base.Function(ctx, range, Destination(sheet), function, arguments);
        protected override TransformedSymbol CellCall(ModContext ctx, SymbolRange range, RowCol cell, IReadOnlyList<TransformedSymbol> arguments)
            => Area(ctx.Sheet, new(cell)) is ReferenceArea area ? base.CellCall(ctx, range, area.First, arguments) : Gone(ctx, range);
        public override TransformedSymbol Reference3D(ModContext ctx, SymbolRange range, string firstSheet, string lastSheet, ReferenceArea reference) {
            int a = sheetOrder.FindIndex(s => s.Equals(firstSheet, StringComparison.OrdinalIgnoreCase)), b = sheetOrder.FindIndex(s => s.Equals(lastSheet, StringComparison.OrdinalIgnoreCase));
            if (a < 0 || b < 0) throw new Exception("A three-dimensional formula refers to an unknown worksheet.");
            var run = sheetOrder.Skip(Math.Min(a,b)).Take(Math.Abs(b-a)+1).Where(s => !Deleted(s)).ToList();
            if (run.Count == 0) return Gone(ctx, range);
            if (NewValues || run.Count <= Math.Abs(b-a)) Lost = true;
            if (a > b) run.Reverse();
            var areas = run.Select(s => Area(s,reference)).Distinct().ToList();
            // Excel keeps a 3-D coordinate when only some constituent sheets move.
            // A grouped edit with the same shift on every sheet moves it as one range.
            var moved = areas.Count == 1 ? areas[0] : reference;
            if (moved is not ReferenceArea area) return Gone(ctx, range);
            // Without its first or last worksheet, the run ends at the next one inside it.
            return run.Count == 1 && a != b ? base.SheetReference(ctx, range, Destination(run[0]), area)
                : base.Reference3D(ctx, range, Destination(run[0]), Destination(run[^1]), area);
        }
    }

    // True when a formula refers to a deleted worksheet or its table.
    static bool InsertWorkbookColumns(string sourcePath, string targetPath, List<SheetInserts> inserts, List<SheetData> patches = null, List<WorksheetEdit> tabs = null,
                                      string shiftSheet = null, Shift shift = null, List<WorksheetEdit> settings = null, int applied = 0, bool hold = false,
                                      TableGifts told = null) {
        using var source = ZipFile.OpenRead(sourcePath);
        var package = new Package(source, true);
        var book = ReadXml(source, "xl/workbook.xml");
        var names = book.Root.Element(S + "sheets").Elements(S + "sheet").Select(e => (string)e.Attribute("name")).ToList();
        if (tabs != null) {
            var origins = tabs.ToDictionary(t => t.Name, t => t.SourceName);
            inserts = inserts.Where(s => origins[s.Name] != null).Select(s => s with { Name = origins[s.Name] }).ToList();
        }
        var refs = new ColumnReferences(inserts, names, tabs, shiftSheet, shift, settings) {
            Hold = hold, Told = told, NewValues = patches?.Any(s => s.Columns.Values.Any(c => c.Rows.Count > 0)) == true,
            Styles = shift?.Insert == true || inserts.Any(s => s.Inserts?.Count > 0) ? CellStyles.Open(source) : null
        };
        foreach (var info in package.Sheets.Where(s => refs.Deleted(s.Name)))
            foreach (var (type, part) in PartRelations(source, info.Entry).Where(r => r.type.EndsWith("/table")))
                if ((string)ReadXml(source, part).Root.Attribute("displayName") is string table) refs.DeletedTables.Add(table);
        if (shift != null) refs.Tables.AddRange(ShiftedTable.Read(source, package.Sheets.Single(s => refs.Step(s.Name) != null), shift));
        var replaced = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        var sheetParts = package.Sheets.ToDictionary(s => s.Entry, s => s, StringComparer.OrdinalIgnoreCase);
        var headers = new Dictionary<string, SortedDictionary<int, List<XElement>>>(StringComparer.OrdinalIgnoreCase);
        // Cache fields, slicer field IDs, rich-value metadata and connection definitions
        // are not sheet coordinates. Keep their identities and payloads; only their
        // source ranges and the owning sheet's visible objects need relocation.
        AdjustPivotSources(source, replaced, refs);
        AdjustConnectionParameters(source, replaced, refs);
        foreach (var name in book.Descendants(S + "definedName").ToList()) {
            int? index = (int?)name.Attribute("localSheetId");
            string context = index.HasValue && index >= 0 && index < names.Count ? names[index.Value] : null;
            if (refs.Deleted(context)) continue;
            if (GraphAnchorName((string)name.Attribute("name")) && GraphReference(name, package) is GraphicalAnchor anchor &&
                (refs.Deleted(anchor.Sheet) || refs.Step(anchor.Sheet)?.Deletes(anchor.Row, ParseAddress(anchor.Column + "1").col) == true)) {
                name.Remove();
                continue;
            }
            string value = refs.Formula(name.Value, context);
            if (value != name.Value && ((string)name.Attribute("name")).StartsWith("_xlnm.", StringComparison.OrdinalIgnoreCase)) {
                value = ColumnReferences.WithoutLost(value);
                if (value == "") { name.Remove(); continue; }
            }
            name.Value = value;
        }
        replaced["xl/workbook.xml"] = book;
        // Relations tie tables, drawings and comments to their owning worksheet.
        foreach (var info in package.Sheets) {
            if (refs.Deleted(info.Name)) continue;
            var slash = info.Entry.LastIndexOf('/');
            string relPath = info.Entry.Substring(0, slash + 1) + "_rels/" + info.Entry.Substring(slash + 1) + ".rels";
            if (Entry(source, relPath) == null) continue;
            foreach (var rel in ReadXml(source, relPath).Root.Elements(PackageRel + "Relationship")) {
                if ((string)rel.Attribute("TargetMode") == "External") continue;
                string type = (string)rel.Attribute("Type") ?? "", target = (string)rel.Attribute("Target");
                string part = Uri.UnescapeDataString(new Uri(new Uri("http://package/" + info.Entry), target).AbsolutePath.TrimStart('/'));
                if (type.EndsWith("/vmlDrawing")) {
                    var drawing = ReadXml(source, part);
                    AdjustVml(drawing, info.Name, refs);
                    replaced[part] = drawing;
                } else if (type.EndsWith("/table")) {
                    var shifted = refs.Tables.FirstOrDefault(t => t.Part == part);
                    var table = shifted?.Document ?? ReadXml(source, part);
                    ExpandTable(source, part, table, info.Name, refs, headers, patches, replaced,
                        applied > 0 ? settings.FirstOrDefault(e => e.SourceName == info.Name) : null, applied);
                    AdjustFeatures(table.Root, info.Name, refs, done: shifted?.Adjust(table.Root, refs));
                    replaced[part] = table;
                    foreach (var (queryType,queryPart) in PartRelations(source,part).Where(r=>r.type.EndsWith("/queryTable"))) {
                        if (replaced.ContainsKey(queryPart)) continue; // expanded query already adjusted
                        var query = ReadXml(source,queryPart); AdjustFeatures(query.Root,info.Name,refs,done: shifted?.Adjust(query.Root,refs)); replaced[queryPart] = query;
                    }
                } else if ((type.EndsWith("/comments") || type.EndsWith("/threadedComment"))) {
                    var comments = ReadXml(source, part);
                    foreach (var cell in comments.Descendants().Where(e => e.Name.LocalName is "comment" or "threadedComment").ToList()) {
                        string at = refs.Range((string)cell.Attribute("ref"), info.Name);
                        if (at == "") cell.Remove(); else cell.SetAttributeValue("ref", at);
                    }
                    replaced[part] = comments;
                } else if (type.EndsWith("/drawing")) {
                    var drawing = ReadXml(source, part);
                    AdjustFeatures(drawing.Root, info.Name, refs);
                    replaced[part] = drawing;
                } else if (type.EndsWith("/ctrlProp")) {
                    var control = ReadXml(source, part);
                    AdjustFeatures(control.Root, info.Name, refs);
                    replaced[part] = control;
                } else if (type.EndsWith("/queryTable") || type.EndsWith("/singleCellTable")) {
                    var query = ReadXml(source,part); AdjustFeatures(query.Root,info.Name,refs); replaced[part] = query;
                } else if (type.EndsWith("/pivotTable")) {
                    var pivot = ReadXml(source, part);
                    // Excel itself prohibits splitting a pivot report. Moving the
                    // complete report leaves pivot-field indices and cache IDs intact.
                    foreach (var location in pivot.Descendants(S+"location")) {
                        if (!refs.Intact((string)location.Attribute("ref"), info.Name, "a PivotTable report"))
                            throw new Exception("This would delete a PivotTable report. Delete it in Excel first.");
                        location.SetAttributeValue("ref", refs.Range((string)location.Attribute("ref"), info.Name));
                    }
                    // Pivot-area references are offsets within the report, not A1
                    // coordinates on the sheet: they deliberately remain unchanged.
                    replaced[part] = pivot;
                }

            }
        }
        // Chart series on any sheet may refer to the moved data. Drop their obsolete caches.
        bool results = refs.Lost;
        foreach (var entry in source.Entries.Where(e => e.FullName.StartsWith("xl/charts/") && e.FullName.EndsWith(".xml"))) {
            var chart = ReadXml(source, entry.FullName);
            XNamespace c = "http://schemas.openxmlformats.org/drawingml/2006/chart";
            foreach (var formula in chart.Descendants().Where(e=>e.Name == c+"f" || e.Name.LocalName == "f" && e.Name.NamespaceName == "http://schemas.microsoft.com/office/drawing/2014/chartex")) formula.Value = refs.Formula(formula.Value, null);
            if (!hold) chart.Descendants().Where(e => e.Name == c+"numCache" || e.Name == c+"strCache").Remove();
            replaced[entry.FullName] = chart;
        }
        refs.Lost = results;    // a chart changes no result
        // Cached calculation order is obsolete after insertion. Remove both its relationship
        // and its content-type declaration, as well as the part itself.
        string chainPart = null;
        var relationships = ReadXml(source, "xl/_rels/workbook.xml.rels");
        foreach (var rel in relationships.Root.Elements().Where(e => ((string)e.Attribute("Type") ?? "").EndsWith("/calcChain")).ToList()) {
            chainPart = ResolveTarget((string)rel.Attribute("Target")); rel.Remove();
        }
        if (chainPart != null) {
            replaced["xl/_rels/workbook.xml.rels"] = relationships;
            var types = ReadXml(source, "[Content_Types].xml");
            types.Root.Elements().Where(e => ((string)e.Attribute("PartName"))?.TrimStart('/') == chainPart).Remove();
            replaced["[Content_Types].xml"] = types;
        }
        var created = new Dictionary<string, XDocument>();
        var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (tabs != null) {
            if (!replaced.TryGetValue("[Content_Types].xml", out var types)) types = ReadXml(source, "[Content_Types].xml");
            RewriteTabs(source, package, book, relationships, types, tabs, created, removed);
            replaced["[Content_Types].xml"] = types;
            replaced["xl/_rels/workbook.xml.rels"] = relationships;
        }
        using var output = new ZipArchive(File.Create(targetPath), ZipArchiveMode.Create);
        foreach (var (part, content) in created) {
            using var into = output.CreateEntry(part, CompressionLevel.Optimal).Open();
            SavePart(content, into);
        }
        foreach (var entry in source.Entries) {
            if (entry.FullName.EndsWith('/') || entry.FullName == chainPart || removed.Contains(entry.FullName) || refs.Styles?.Is(entry) == true) continue;
            using var into = output.CreateEntry(entry.FullName, CompressionLevel.Optimal).Open();
            if (replaced.TryGetValue(entry.FullName, out var doc)) { SavePart(doc, into); continue; }
            if (sheetParts.TryGetValue(entry.FullName, out var sheet)) InsertSheet(entry, into, sheet.Name, refs, headers.GetValueOrDefault(sheet.Name));
            else { using var from = entry.Open(); from.CopyTo(into); }
        }
        refs.Styles?.CopyTo(output, source);
        return refs.Lost;
    }

    // Takes out an element whose cells are deleted, and each container that this leaves empty, which Excel would not accept.
    // False when nothing of root is left.
    static bool WithoutFeature(XElement node, XElement root) {
        while (node != root) {
            var parent = node.Parent;
            if (parent == null) return true;    // went with an earlier one
            node.Remove();
            if (parent.Attribute("count") != null) parent.SetAttributeValue("count", parent.Elements().Count());
            if (parent.Attribute("manualBreakCount") != null) parent.SetAttributeValue("manualBreakCount", parent.Elements().Count(e => XmlFlag(e, "man")));
            if (parent.HasElements && node.Name.LocalName != "sparklines" || parent.Name.LocalName == "customSheetView") return true;
            node = parent;
        }
        return false;
    }

    // Excel anchors a rule at the bounding corner of all its ranges. In
    // D2:D4 B5:B8 this is B2, even though B2 itself is not in the rule.
    static FormulaRegion[] RuleAreas(string applied) =>
        applied.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
            .Select(a => FormulaResultRegion(a) ?? throw new Exception("Make this change to the validation or formatting rule in Excel."))
            .ToArray();

    // Whether one formula may no longer fit every cell of a rule: its cells
    // move, or cells that it reads by relative references, here or on
    // another worksheet, as Control!B5 for D5:D8 does.
    // A partial shift can hit a reference in the middle of an otherwise
    // untouched rule. For E1:H1 testing A8, moving B8 affects F1 only.
    // Partition the rule where each relative reference enters or leaves
    // that band, without walking a whole worksheet row or column.
    sealed class RuleBands(ColumnReferences refs, string sheet) : FormulaCopy {
        readonly Shift step = refs.Moving;
        readonly bool here = refs.Moves(sheet);
        readonly List<int> reads = new();
        public bool Compare { get; private set; }
        public bool Complex { get; private set; }
        public readonly List<ReferenceArea> MovingReferences = new();
        // The rows or columns of the rule at the edges of the band, for a rule judged from this row or column.
        public IEnumerable<int> Edges(int corner) {
            if (step is not { Whole: false }) yield break;
            int first = (step.Vertical ? step.Col : step.Row) + 1, last = first + (step.Vertical ? step.Width : step.Height) - 1;
            int across = step.Vertical ? MaxCols : MaxRows; // A reference may have passed the end of the sheet.
            foreach (int offset in reads.SelectMany(n => new[] { n-corner, n-corner-across, n-corner+across }).Append(0).Distinct())
                foreach (int edge in new[] { first-1, first, last, last+1 }) yield return edge - offset;
        }
        void Include(RowCol p) {
            bool rows = p.RowType == ReferenceAxisType.Relative, cols = p.ColumnType == ReferenceAxisType.Relative;
            Compare |= rows || cols;
            if (step?.Vertical == true ? cols : rows) reads.Add(step?.Vertical == true ? p.ColumnValue : p.RowValue);
        }
        void Include(string name, ReferenceArea area) {
            if (here || refs.Moves(name)) { Include(area.First); Include(area.Second); }
            if (refs.Moves(name)) MovingReferences.Add(area);
        }
        public override TransformedSymbol Reference(ModContext ctx, SymbolRange range, ReferenceArea area) {
            Include(ctx.Sheet, area); return base.Reference(ctx, range, area);
        }
        public override TransformedSymbol SheetReference(ModContext ctx, SymbolRange range, string sheet, ReferenceArea area) {
            Include(sheet, area); return base.SheetReference(ctx, range, sheet, area);
        }
        public override TransformedSymbol BangReference(ModContext ctx, SymbolRange range, ReferenceArea area) {
            Include(ctx.Sheet, area); return base.BangReference(ctx, range, area);
        }
        public override TransformedSymbol Reference3D(ModContext ctx, SymbolRange range, string a, string b, ReferenceArea area) {
            Complex = true; Include(area.First); Include(area.Second); return base.Reference3D(ctx, range, a, b, area);
        }
        protected override TransformedSymbol CellCall(ModContext ctx, SymbolRange range, RowCol cell, IReadOnlyList<TransformedSymbol> args) {
            Include(ctx.Sheet, new(cell)); return base.CellCall(ctx, range, cell, args);
        }
    }

    // Compare the two ends of each stretch of cells that moves as a unit.
    // A reference can be lost immediately after a cut even if the outer
    // endpoints still agree (B3>B2 on B3:B8, deleting row 5).
    static IEnumerable<(int row,int col)> RuleCells(FormulaRegion area, string sheet, ColumnReferences refs, List<int> edges) {
        var step = refs.Step(sheet);
        var inserts = refs.For(sheet);
        bool vertical = refs.Moving?.Vertical == true;
        int low = (vertical ? area.FirstRow : area.FirstColumn) + 1;
        int high = (vertical ? area.LastRow : area.LastColumn) + 1;
        int first = (vertical ? area.FirstColumn : area.FirstRow) + 1;
        int last = (vertical ? area.LastColumn : area.LastRow) + 1;
        var ends = new HashSet<int> { low, high };
        if (step != null) {
            ends.Add(step.Start - 1);
            ends.Add(step.Insert ? step.Start : step.Start + step.Size);
        } else {
            // Batched column insertions use the positions after preceding insertions.
            for (int i = 0; i < inserts.Count; i++) {
                int before = inserts[i].Col;
                for (int j = i-1; j >= 0; j--)
                    if (before > inserts[j].Col) before = Math.Max(inserts[j].Col, before - inserts[j].Count);
                ends.Add(before);
                ends.Add(before + 1);
            }
        }
        var crosses = new HashSet<int> { first, last };
        crosses.UnionWith(edges.Where(n => n >= first && n <= last));
        foreach (int along in ends.Where(n => n >= low && n <= high))
            foreach (int cross in crosses) yield return vertical ? (along,cross) : (cross,along);
    }

    static void RebaseRule(XElement rule, string sheet, ColumnReferences refs, HashSet<XElement> adjusted) {
        string applied = (string)rule.Attribute("sqref") ?? (string)rule.Element(Xm + "sqref");
        if (!refs.AnyMoves || string.IsNullOrWhiteSpace(applied)) return;
        var formulas = rule.Descendants().Where(e => !e.HasElements && !string.IsNullOrWhiteSpace(e.Value) &&
            (e.Name == S+"formula" || e.Name == S+"formula1" || e.Name == S+"formula2" || e.Name == Xm+"f")).ToList();
        foreach (var f in formulas) {
            bool equals = f.Value.StartsWith('=');
            try {
                string text = equals ? f.Value.Substring(1) : f.Value;
                var bands = new RuleBands(refs, sheet);
                Rewrite(text, sheet, 1, 1, bands);
                if (!bands.Compare) continue; // The same for every cell: adjusted like any other formula.
                var after = RuleAreas(refs.RuleRange(applied, sheet));
                if (after.Length == 0) return;
                var before = RuleAreas(applied);
                int oldRow = before.Min(a => a.FirstRow)+1, oldCol = before.Min(a => a.FirstColumn)+1;
                int newRow = after.Min(a => a.FirstRow)+1, newCol = after.Min(a => a.FirstColumn)+1;
                var edges = bands.Edges(refs.Moving?.Vertical == true ? oldCol : oldRow).ToList();
                string common = null;
                foreach (var area in before)
                    foreach (var (row,col) in RuleCells(area,sheet,refs,edges)) {
                        if (refs.Cell(sheet,row,col) is not (int r, int c)) continue;
                        string moved = refs.Formula(Relocate(text,oldRow,oldCol,row,col),sheet,row,col);
                        string pattern = Relocate(moved,r,c,1,1);
                        common ??= pattern;
                        if (pattern != common)
                            throw new Exception("This edit needs separate validation or conditional formatting rules. Make the change in Excel.");
                    }
                if (common == null) throw new Exception("Make this change to the validation or formatting rule in Excel.");
                f.Value = (equals ? "=" : "") + Relocate(common,1,1,newRow,newCol);
                adjusted.Add(f); // Already transformed. The sqref itself still needs its normal update.
            } catch (ParsingException) {
                throw new Exception("Make this change to the validation or formatting rule in Excel.");
            }
        }
    }

    // False when the element describes deleted cells only, and is to be left out.
    static bool AdjustFeatures(XElement element, string sheet, ColumnReferences refs, List<ColumnReferences> edits = null, bool alone = false, HashSet<XElement> done = null) {
        bool moving = refs.For(sheet).Count > 0;
        var gone = new List<XElement>();
        var adjusted = done ?? new HashSet<XElement>();
        foreach (var node in element.DescendantsAndSelf().ToList()) {
            if (adjusted.Contains(node)) continue;
            if (edits != null && node.Parent?.Name == S+"ext" &&
                (node.Name == Rule14+"conditionalFormattings" || node.Name == Rule14+"dataValidations")) {
                // Skip the old descendants in the snapshot below. Both the
                // formulas and the xm:sqref already move in MoveRuleGroup.
                adjusted.UnionWith(node.Descendants());
                if (!MoveRuleGroup(node,sheet,refs,edits,alone)) gone.Add(node);
                continue;
            }
            // MS-XLSX xm:f and xm:sqref explicitly expose coordinates even for
            // otherwise unknown extension payloads. Do not rewrite unrelated IDs.
            if (node.Name.Namespace == Xm && node.Name.LocalName is "f" or "sqref") {
                node.Value = node.Name.LocalName == "f" ? refs.Formula(node.Value,sheet) :
                    node.Parent?.Name.LocalName is "dataValidation" or "conditionalFormatting" ?
                        refs.RuleRange(node.Value,sheet) : refs.Range(node.Value,sheet);
                if (node.Value == "" && node.Name.LocalName == "sqref") gone.Add(node.Parent ?? node);
                continue;
            }
            if (node.Name.Namespace != S && !IsExcelExtension(node.Name.Namespace)) continue;
            string kind = node.Name.LocalName;
            if (kind is "dataValidation" or "conditionalFormatting") RebaseRule(node, sheet, refs, adjusted);
            if (kind == "brk") { if (!MoveBreak(node, sheet, refs)) gone.Add(node); continue; }
            if (refs.Step(sheet) is Shift step) {
                // Whole rows and columns stretch and shrink a merged range, as in Excel.
                if (kind == "mergeCell" && !step.Whole && !step.Intact((string)node.Attribute("ref"), "merged cells") ||
                    kind == "autoFilter" && !step.Intact((string)node.Attribute("ref"), "an AutoFilter")) { gone.Add(node); continue; }
                if (kind is "selection" or "sheetView" or "pane") {
                    foreach (string key in new[] { "activeCell", "topLeftCell", "sqref" })
                        if (node.Attribute(key) is XAttribute a) {
                            string at;
                            try { at = refs.Range(a.Value, sheet); }
                            catch (Exception) { at = "A1"; }
                            a.Value = at != "" ? at : refs.NearCell(a.Value, sheet);
                        }
                    if (kind == "pane" && step.Whole && (string)node.Attribute("state") is "frozen" or "frozenSplit" &&
                        node.Attribute(step.Vertical ? "ySplit" : "xSplit") is XAttribute boundary) {
                        int position = (int)boundary;
                        if (position >= step.Start) boundary.Value = (step.Insert ? position + step.Size : Math.Max(position - step.Size, step.Start - 1)).ToString(CultureInfo.InvariantCulture);
                        if (boundary.Value == "0") Unfreeze(node, boundary);
                    }
                    continue;
                }
            }
            if (moving && !refs.ExplicitLockChange(sheet) && kind == "sheetProtection" && (string)node.Attribute("sheet") is "1" or "true" && (string)node.Attribute("insertColumns") is not ("0" or "false"))
                throw new Exception($"Worksheet '{sheet}' is protected against column insertion. Unprotect it in Excel or write the results in a new worksheet.");
            if (!node.HasElements && kind is "formula" or "formula1" or "formula2" or "calculatedColumnFormula" or "totalsRowFormula") node.Value = refs.Formula(node.Value, sheet);
            string context = kind == "dataRef" && node.Attribute("sheet") != null ? (string)node.Attribute("sheet") : sheet;
            bool external = kind == "dataRef" && node.Attribute(Rel+"id") != null;
            if (kind == "dataRef" && !external && refs.Deleted(context)) { gone.Add(node); continue; }
            if (kind == "dataRef" && !external && node.Attribute("sheet") != null) node.SetAttributeValue("sheet", refs.Destination(context));
            foreach (var attr in node.Attributes().ToList()) {
                if (attr.Name.Namespace != XNamespace.None) continue;
                if (attr.Name.LocalName is "ref" or "sqref" or "activeCell" or "topLeftCell" or "syncRef" || kind is "inputCells" or "cellWatch" or "singleXmlCell" && attr.Name.LocalName == "r") if (!external) {
                    string at = attr.Name.LocalName == "sqref" && kind is "dataValidation" or "conditionalFormatting"
                        ? refs.RuleRange(attr.Value,context) : refs.Range(attr.Value,context);
                    if (at != "") attr.Value = at;
                    else if (attr.Name.LocalName is "activeCell" or "topLeftCell" or "syncRef") attr.Value = refs.NearCell(attr.Value,context);
                    else gone.Add(node);
                }
                if (attr.Name.LocalName is "fmlaLink" or "fmlaRange" or "fmlaTxbx" or "linkedCell" or "listFillRange") attr.Value = refs.Formula(attr.Value, sheet);
                if (kind == "webPublishItem" && attr.Name.LocalName == "sourceRef") { attr.Value = refs.Range(attr.Value,sheet); if (attr.Value == "") gone.Add(node); }
                // A link to deleted cells keeps its address, as in Excel.
                if (kind == "hyperlink" && attr.Name.LocalName == "location" && refs.Formula(attr.Value, sheet) is string place && place != "#REF!") attr.Value = place;
            }
            if (kind == "mergeCell" && refs.Step(sheet) != null && FormulaResultRegion((string)node.Attribute("ref")) is { } merged &&
                merged.FirstRow == merged.LastRow && merged.FirstColumn == merged.LastColumn) gone.Add(node);
            if (kind == "cfvo" && (string)node.Attribute("type") == "formula" && node.Attribute("val") is XAttribute threshold) threshold.Value = refs.Formula(threshold.Value,sheet);
            if (moving && kind == "autoFilter" && node.Attribute("ref") != null) {
                // colId is relative to the left edge of the filter range; insertion inside a
                // filter shifts only filter columns to its right.
                // The original range was shifted above, so invert its first column for each step.
                var (_, endFirst) = ParseAddress(((string)node.Attribute("ref")).Split(':')[0]);
                int first = endFirst;
                foreach (var ins in refs.For(sheet).AsEnumerable().Reverse()) if (first > ins.Col + ins.Count) first -= ins.Count;
                foreach (var fc in node.Elements(S+"filterColumn")) {
                    int originalCol = first + (int)fc.Attribute("colId");
                    fc.SetAttributeValue("colId", refs.Column(sheet,originalCol)-endFirst);
                }
            }
            if (moving && kind == "pane" && (string)node.Attribute("state") is "frozen" or "frozenSplit" && node.Attribute("xSplit") is XAttribute split) {
                int boundary = int.Parse(split.Value, CultureInfo.InvariantCulture);
                foreach (var ins in refs.For(sheet)) if (ins.Col < boundary) boundary += ins.Count;
                split.Value = boundary.ToString(CultureInfo.InvariantCulture);
            }
        }
        AdjustDrawing(element, sheet, refs);
        bool left = true;
        foreach (var node in gone.Distinct()) left &= WithoutFeature(node, element);
        return left;
    }

    // As in Excel, a manual page break belongs to the row below it, or to the column on its right: it moves with it and is deleted
    // with it. Cells that are shifted within some rows or columns only leave it where it is.
    static bool MoveBreak(XElement node, string sheet, ColumnReferences refs) {
        bool rows = node.Parent?.Name == S + "rowBreaks";
        int at = ((int?)node.Attribute("id") ?? 0) + 1;
        if (refs.Lines(sheet, at, at, rows) is not (int next, _) || next == 1 && at > 1) return false;     // none can stand before the first row or column
        node.SetAttributeValue("id", next - 1);
        // One that was set for a print area ends with it.
        if (node.Attribute("max") == null) return true;
        if (refs.Lines(sheet, ((int?)node.Attribute("min") ?? 0) + 1, (int)node.Attribute("max") + 1, !rows) is not (int first, int last)) return false;
        if (first != 1 || node.Attribute("min") != null) node.SetAttributeValue("min", first - 1);
        node.SetAttributeValue("max", last - 1);
        return true;
    }

    // Deleting the last frozen row or column leaves the other axis frozen, or none.
    static void Unfreeze(XElement pane, XAttribute split) {
        var view = pane.Parent;
        string other = split.Name.LocalName == "ySplit" ? "xSplit" : "ySplit", keep = other == "xSplit" ? "topRight" : "bottomLeft";
        split.Remove();
        bool frozen = ((double?)pane.Attribute(other) ?? 0) > 0;
        var selections = view?.Elements(S + "selection").ToList() ?? new();
        var chosen = selections.FirstOrDefault(s => (string)s.Attribute("pane") == (string)pane.Attribute("activePane")) ?? selections.FirstOrDefault();
        selections.Where(s => s != chosen).Remove();
        chosen?.SetAttributeValue("pane", frozen ? keep : null);
        if (frozen) pane.SetAttributeValue("activePane", keep); else if (view != null) pane.Remove();
    }

    static void MoveCellFormula(XElement cell, int rowNumber, int col, string sheet, ColumnReferences refs, Dictionary<string,(string text,int row,int col)> shared) {
        var f = cell.Element(S+"f");
        if (f == null) return;
        string type = (string)f.Attribute("t");
        if (type == "dataTable") {
            if (f.Attribute("ref") is XAttribute table) {
                refs.Intact(table.Value, sheet, "a what-if data table");
                table.Value = refs.Range(table.Value, sheet);
            }
            foreach (string input in new[] { "r1", "r2" })
                if (f.Attribute(input) is XAttribute reference) {
                    string at = refs.Range(reference.Value,sheet);
                    if (at != "") reference.Value = at; else f.SetAttributeValue(input == "r1" ? "del1" : "del2", 1);
                }
        }
        if (type == "shared") {
            string id = (string)f.Attribute("si");
            if (id == null || !shared.TryGetValue(id,out var master)) throw new Exception("A shared formula has no master expression.");
            try { f.Value = Relocate(refs.WithSheetRanges(master.text),master.row,master.col,rowNumber,col); }
            catch (ParsingException) { throw ColumnReferences.Unreadable(sheet); }
            f.Attribute("t")?.Remove(); f.Attribute("si")?.Remove(); f.Attribute("ref")?.Remove();
        }
        if (type == "array" && f.Attribute("ref") is XAttribute range) {
            refs.Intact(range.Value,sheet,"an array formula"); range.Value = refs.Range(range.Value,sheet);
        }
        f.Value = refs.Formula(f.Value,sheet,rowNumber,col);
        if (refs.MayFollow(f.Value)) refs.Lost = true;
        if (refs.Hold) return;
        cell.Elements(S+"v").Remove(); cell.Elements(S+"is").Remove(); cell.Attribute("t")?.Remove();
    }

    static void InsertSheet(ZipArchiveEntry entry, Stream output, string sheet, ColumnReferences refs, SortedDictionary<int, List<XElement>> headers) {
        // Shared masters may follow their dependants in a valid file. Collect them first.
        var shared = new Dictionary<string,(string text,int row,int col)>();
        bool extendedPriorities = false;
        var step = refs.Step(sheet);
        var fresh = step?.Insert == true ? new NewCells(step,refs) : null;
        using (var input = entry.Open()) using (var scan = XmlReader.Create(input)) {
            int row = 0, col = 0;
            while (scan.Read()) {
                if (scan.NodeType == XmlNodeType.Element && scan.LocalName == "cfRule" && scan.NamespaceURI != MainNs)
                    extendedPriorities = true;
                if (scan.NodeType != XmlNodeType.Element || scan.NamespaceURI != MainNs) continue;
                if (scan.LocalName == "col") fresh?.ReadColumns(scan);
                if (scan.LocalName == "row") { row = int.TryParse(scan.GetAttribute("r"), out var rowIndex) ? rowIndex : row+1; col = 0; fresh?.ReadRow(scan,row); }
                if (scan.LocalName == "c") {
                    if (scan.GetAttribute("r") is string address) (row,col) = ParseAddress(address); else col++;
                    if (step != null) foreach (var table in refs.Tables) if (table.Shows(row,col)) table.Look(col,scan.GetAttribute("s"),scan.GetAttribute("cm"));
                    fresh?.ReadCell(row,col,scan.GetAttribute("s"));
                }
                if (scan.LocalName != "f" || scan.GetAttribute("t") != "shared") continue;
                string id = scan.GetAttribute("si");
                using var subtree = scan.ReadSubtree();
                var f = XElement.Load(subtree);
                if (f.Value.Length > 0) shared[id] = (f.Value,row,col);
            }
        }
        using var from = entry.Open();
        using var reader = XmlReader.Create(from, new XmlReaderSettings { IgnoreWhitespace = false });
        using var writer = XmlWriter.Create(output, PartSettings());
        bool more = reader.Read();
        int rowNumber = 0;
        bool formatsWritten = false;
        var edits = refs.AnyMoves && refs.Moving?.Whole != false ? refs.RuleEdits().ToList() : null;
        while (more) {
            if (step != null && reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == MainNs) {
                if (reader.LocalName == "sheetData") {
                    ShiftData(entry, reader, writer, sheet, refs, shared, step, fresh);
                    more = reader.Read();
                    continue;
                }
                // The original bounding box may be invalid for a partial shift.
                // It is optional. Derive it from the actual cells on reopen.
                if (reader.LocalName == "dimension") { reader.Skip(); more = !reader.EOF; continue; }
            }
            if (reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == MainNs && reader.LocalName != "worksheet" && reader.LocalName != "sheetData") {
                if (edits != null && reader.LocalName == "conditionalFormatting") {
                    if (formatsWritten) throw new Exception("Move these separated formatting rules in Excel.");
                    WriteFormats(reader,writer,sheet,refs,edits,extendedPriorities);
                    formatsWritten = true;
                    more = !reader.EOF;
                    continue;
                }
                var node = (XElement)XNode.ReadFrom(reader);
                if (edits != null && node.Name == S+"dataValidations" && !node.Elements(S+"extLst").Any()) {
                    if (MoveRuleGroup(node,sheet,refs,edits)) node.WriteTo(writer);
                    more = !reader.EOF;
                    continue;
                }
                // A cleared StatsDirect filter cannot constrain a later shift. The final
                // layout writer applies any new filter in the final coordinates.
                if (node.Name == S+"autoFilter" && refs.ExplicitFilterChange(sheet)) { more = !reader.EOF; continue; }
                if (node.Name == S+"row") {
                    rowNumber = (int?)node.Attribute("r") ?? rowNumber+1;
                    WriteMissingHeaderRows(writer, headers, rowNumber);
                    var styles = InsertedCellStyles(node,sheet,refs,rowNumber);
                    node.Attribute("spans")?.Remove();
                    int col = 0;
                    foreach (var cell in node.Elements(S+"c")) {
                        if (cell.Attribute("r") is XAttribute address) (_,col) = ParseAddress(address.Value); else col++;
                        cell.SetAttributeValue("r", ColumnName(refs.Column(sheet,col))+rowNumber.ToString(CultureInfo.InvariantCulture));
                        MoveCellFormula(cell, rowNumber, col, sheet, refs, shared);
                    }
                    MergeRowCells(node,styles);
                    AddTableHeaders(node, rowNumber, headers);
                    AdjustFeaturesInRow(node, sheet, refs);
                } else if (node.Name == S+"cols") {
                    if (step != null) ShiftColumnStyles(node, step); else InsertColumnStyles(node,sheet,refs);
                } else if (!AdjustFeatures(node,sheet,refs,node.Name == S+"extLst" ? edits : null,!formatsWritten)) { more = !reader.EOF; continue; }
                node.WriteTo(writer); more = !reader.EOF; continue;
            }
            switch (reader.NodeType) {
                case XmlNodeType.Element:
                    writer.WriteStartElement(reader.Prefix,reader.LocalName,reader.NamespaceURI); writer.WriteAttributes(reader,true);
                    if (reader.IsEmptyElement) {
                        if (reader.NamespaceURI == MainNs && reader.LocalName == "sheetData") WriteMissingHeaderRows(writer,headers,int.MaxValue);
                        writer.WriteEndElement();
                    }
                    break;
                case XmlNodeType.EndElement:
                    if (reader.NamespaceURI == MainNs && reader.LocalName == "sheetData") WriteMissingHeaderRows(writer, headers, int.MaxValue);
                    writer.WriteFullEndElement(); break;
                case XmlNodeType.XmlDeclaration: writer.WriteStartDocument(); break;
                case XmlNodeType.Text: writer.WriteString(reader.Value); break;
                case XmlNodeType.Whitespace: case XmlNodeType.SignificantWhitespace: writer.WriteWhitespace(reader.Value); break;
                case XmlNodeType.Comment: writer.WriteComment(reader.Value); break;
                case XmlNodeType.ProcessingInstruction: writer.WriteProcessingInstruction(reader.Name,reader.Value); break;
            }
            more = reader.Read();
        }
    }
}
