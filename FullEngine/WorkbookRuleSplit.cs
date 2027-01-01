using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using ClosedXML.Parser;

public static partial class WorkbookIO {
    // Keep the work proportional to the number of references and borders, not
    // the number of worksheet cells. Never save a truncated collection of rules.
    const int MaxRulePieces = 65534;
    static Exception ComplexRule() => new Exception("Make this change to the validation or formatting rules in Excel.");

    static string RuleAddress(FormulaRegion area) {
        static string Cell(int row, int col) => ColumnName(col + 1) + (row + 1).ToString(CultureInfo.InvariantCulture);
        string first = Cell(area.FirstRow,area.FirstColumn);
        return area.FirstRow == area.LastRow && area.FirstColumn == area.LastColumn ? first :
            first + ":" + Cell(area.LastRow,area.LastColumn);
    }

    // Excel writes an apostrophe before [ ] # and ' in the name of a table column: Trial[Dose '[mg']]. The parser reads the name
    // without them, and its own copy of the formula lacks them, which Excel cannot read. Such a reference keeps its text.
    abstract class FormulaCopy : CopyVisitor {
        static TransformedSymbol Same(ModContext ctx, SymbolRange range) => TransformedSymbol.CopyOriginal(ctx.Formula,range);
        public override TransformedSymbol StructureReference(ModContext ctx, SymbolRange range, StructuredReferenceArea area, string first, string last) => Same(ctx,range);
        public override TransformedSymbol StructureReference(ModContext ctx, SymbolRange range, string table, StructuredReferenceArea area, string first, string last) => Same(ctx,range);
        public override TransformedSymbol ExternalStructureReference(ModContext ctx, SymbolRange range, int book, string table, StructuredReferenceArea area, string first, string last) => Same(ctx,range);
        // LOG10( is the function, though LOG10 is the address of a cell too. No other function of Excel has such a name. A cell that
        // is called, as in A5(3), holds a LAMBDA.
        public sealed override TransformedSymbol CellFunction(ModContext ctx, SymbolRange range, RowCol cell, IReadOnlyList<TransformedSymbol> args)
            => string.Compare(ctx.Formula,range.Start,"LOG10(",0,6,StringComparison.OrdinalIgnoreCase) == 0
                ? Function(ctx,range,ctx.Formula.AsSpan(range.Start,5),args) : CellCall(ctx,range,cell,args);
        protected virtual TransformedSymbol CellCall(ModContext ctx, SymbolRange range, RowCol cell, IReadOnlyList<TransformedSymbol> args)
            => base.CellFunction(ctx,range,cell,args);
        // The name of a worksheet that could be read as something else stands in apostrophes, as in the formula engine: 'Q1'!A1,
        // 'RC'!A1, and 'TRUE'!A1, without which Excel drops the formula. The parser writes them only where a character asks for them.
        static TransformedSymbol Named(ModContext ctx, SymbolRange range, TransformedSymbol copy, string first, string last = null) {
            var text = copy.AsSpan();
            if (text[0] == '\'' || Plain(first) && (last == null || Plain(last))) return copy;
            int end = text.IndexOf('!');
            return TransformedSymbol.ToText(ctx.Formula,range,$"'{text[..end]}'{text[end..]}");
        }
        static bool Plain(string sheet) => StatsDirect.Formulas.StructureText.BeforeMark(sheet) == sheet;
        public override TransformedSymbol SheetReference(ModContext ctx, SymbolRange range, string sheet, ReferenceArea area)
            => Named(ctx,range,base.SheetReference(ctx,range,sheet,area),sheet);
        public override TransformedSymbol Reference3D(ModContext ctx, SymbolRange range, string first, string last, ReferenceArea area)
            => Named(ctx,range,base.Reference3D(ctx,range,first,last,area),first,last);
        public override TransformedSymbol SheetName(ModContext ctx, SymbolRange range, string sheet, string name)
            => Named(ctx,range,base.SheetName(ctx,range,sheet,name),sheet);
        public override TransformedSymbol Function(ModContext ctx, SymbolRange range, string sheet, ReadOnlySpan<char> function, IReadOnlyList<TransformedSymbol> args)
            => Named(ctx,range,base.Function(ctx,range,sheet,function,args),sheet);
        public override TransformedSymbol ExternalSheetReference(ModContext ctx, SymbolRange range, int book, string sheet, ReferenceArea area)
            => Named(ctx,range,base.ExternalSheetReference(ctx,range,book,sheet,area),sheet);
        public override TransformedSymbol ExternalReference3D(ModContext ctx, SymbolRange range, int book, string first, string last, ReferenceArea area)
            => Named(ctx,range,base.ExternalReference3D(ctx,range,book,first,last,area),first,last);
        public override TransformedSymbol ExternalSheetName(ModContext ctx, SymbolRange range, int book, string sheet, string name)
            => Named(ctx,range,base.ExternalSheetName(ctx,range,book,sheet,name),sheet);
        public override TransformedSymbol ExternalFunction(ModContext ctx, SymbolRange range, int book, string sheet, ReadOnlySpan<char> function, IReadOnlyList<TransformedSymbol> args)
            => Named(ctx,range,base.ExternalFunction(ctx,range,book,sheet,function,args),sheet);
    }

    // The formula of a rule, or one that cells share, as another cell reads it. A relative reference that passes the last row or
    // column goes on from the first, as in Excel: A1<>A1048576 on all of column A compares each row with the one above.
    sealed class Relocation(int rows, int cols) : FormulaCopy {
        internal static int On(int n, int edge) => ((n-1) % edge + edge) % edge + 1;
        RowCol At(RowCol c) => new(c.RowType, c.RowType == ReferenceAxisType.Relative ? On(c.RowValue+rows,MaxRows) : c.RowValue,
            c.ColumnType, c.ColumnType == ReferenceAxisType.Relative ? On(c.ColumnValue+cols,MaxCols) : c.ColumnValue, c.Style);
        ReferenceArea At(ReferenceArea area) => new(At(area.First),At(area.Second));
        TransformedSymbol Keep(ModContext ctx, SymbolRange range, ReferenceArea area, Func<ReferenceArea,TransformedSymbol> copy) {
            var moved = At(area);
            return ColumnReferences.KeepRange(ctx,range,moved,copy(moved));
        }
        public override TransformedSymbol Reference(ModContext ctx, SymbolRange range, ReferenceArea area)
            => Keep(ctx,range,area,a => base.Reference(ctx,range,a));
        public override TransformedSymbol SheetReference(ModContext ctx, SymbolRange range, string sheet, ReferenceArea area)
            => Keep(ctx,range,area,a => base.SheetReference(ctx,range,sheet,a));
        public override TransformedSymbol BangReference(ModContext ctx, SymbolRange range, ReferenceArea area)
            => Keep(ctx,range,area,a => base.BangReference(ctx,range,a));
        public override TransformedSymbol Reference3D(ModContext ctx, SymbolRange range, string first, string last, ReferenceArea area)
            => Keep(ctx,range,area,a => base.Reference3D(ctx,range,first,last,a));
        public override TransformedSymbol ExternalSheetReference(ModContext ctx, SymbolRange range, int book, string sheet, ReferenceArea area)
            => Keep(ctx,range,area,a => base.ExternalSheetReference(ctx,range,book,sheet,a));
        public override TransformedSymbol ExternalReference3D(ModContext ctx, SymbolRange range, int book, string first, string last, ReferenceArea area)
            => Keep(ctx,range,area,a => base.ExternalReference3D(ctx,range,book,first,last,a));
        protected override TransformedSymbol CellCall(ModContext ctx, SymbolRange range, RowCol cell, IReadOnlyList<TransformedSymbol> args)
            => base.CellCall(ctx,range,At(cell),args);
    }
    static string Relocate(string formula, int row, int col, int toRow, int toCol) =>
        row == toRow && col == toCol ? formula : Rewrite(formula,"",row,col,new Relocation(toRow-row,toCol-col));
    // The formula as the visitor changes it, or as it is where that changes nothing. An equals sign may stand before it in the file.
    static string Rewrite(string formula, string sheet, int row, int col, CopyVisitor visitor) {
        int from = 0;
        while (from < formula.Length && (formula[from] == '=' || char.IsWhiteSpace(formula[from]))) from++;
        string plain = ForParser(formula[from..]), now = FormulaConverter.ModifyA1(plain,sheet,row,col,visitor);
        return now == plain ? formula : formula[..from] + now;
    }

    // Partition in the original sheet, then move surviving intervals. An
    // inserted band inherits the pattern of the preceding row or column.
    static IEnumerable<(int first,int last,FormulaRegion target)> PartitionRule(
        FormulaRegion area, bool here, Shift step, SortedSet<int> cuts, int reach) {
        int low = 1 + (step.Vertical ? area.FirstRow : area.FirstColumn);
        int high = 1 + (step.Vertical ? area.LastRow : area.LastColumn);
        // Excel leaves an area whole that lies after the deleted cells and reads nothing after them.
        if (here && !step.Insert && low >= step.Start+step.Size && high+reach < step.Start+step.Size) cuts = new();
        var pieces = new List<(int first,int last,int start,int end)>();
        int first = low;
        foreach (int next in cuts.GetViewBetween(low,high).Append(high+1)) {
            if (next <= first) continue;
            if (!here) pieces.Add((first,next-1,first,next-1));
            else if (step.Follow(first,next-1,true) is (int start,int end))
                pieces.Add((first,next-1,start,step.Insert && next == step.Start ? Math.Min(end+step.Size,step.Edge) : end));
            first = next;
        }
        // A rule that reaches the last row or column goes on reaching it.
        if (here && pieces.Count > 0 && low < high && high == step.Edge) pieces[^1] = pieces[^1] with { end = step.Edge };
        foreach (var (from,to,start,end) in pieces)
            yield return (from,to,step.Vertical ? area with { FirstRow=start-1, LastRow=end-1 } : area with { FirstColumn=start-1, LastColumn=end-1 });
    }

    static readonly XNamespace Rule14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    static List<XElement> RuleFormulas(XElement rule) => rule.Name.Namespace == Rule14 ?
        rule.Descendants(Xm+"f").ToList() : rule.Descendants().Where(e =>
        e.Name == S+"formula" || e.Name == S+"formula1" || e.Name == S+"formula2").ToList();

    static List<XElement> RuleParts(XElement rule, string sheet, ColumnReferences refs) {
        var step = refs.Moving;
        var fields = RuleFormulas(rule);
        if (step == null || fields.Count == 0 || fields.Any(f => f.HasElements || string.IsNullOrWhiteSpace(f.Value)))
            return AdjustFeatures(rule,sheet,refs) ? new() {rule} : new();
        string applied = (string)rule.Attribute("sqref") ?? (string)rule.Element(Xm+"sqref");
        if (string.IsNullOrWhiteSpace(applied)) throw ComplexRule();
        var areas = RuleAreas(applied);
        int top = areas.Min(a=>a.FirstRow)+1, left = areas.Min(a=>a.FirstColumn)+1, bottom = areas.Max(a=>a.LastRow)+1;
        var bands = new RuleBands(refs,sheet);
        string[] texts = fields.Select(f=>f.Value.StartsWith('=') ? f.Value[1..] : f.Value).ToArray();
        foreach (var text in texts) Rewrite(text,sheet,top,left,bands);
        if (!bands.Compare || bands.Complex) return AdjustFeatures(rule,sheet,refs) ? new() {rule} : new();

        bool here = refs.Moves(sheet);
        int edge = step.Edge, lowest = 1, highest = edge;
        var cuts = new SortedSet<int>();
        void Cut(int offset) {
            cuts.Add(step.Start-offset);
            if (!step.Insert) cuts.Add(step.Start+step.Size-offset);
            if (cuts.Count > MaxRulePieces) throw ComplexRule();
        }
        if (here) {
            Cut(0);
            // After a deletion, the new cells at the end of the sheet take the formula of the last ones.
            if (!step.Insert) cuts.Add(edge+1-step.Size);
        }
        var self = new RowCol(ReferenceAxisType.Relative,top,ReferenceAxisType.Relative,left,ReferenceStyle.A1);
        int reach = -edge; // how far on from a cell its rule reads, the cell itself apart
        bool together = here && (step.Insert ? step.Start : step.Start+step.Size) <= (step.Vertical ? top : left);
        foreach (var reference in bands.MovingReferences) {
            // Desktop Excel cuts a rule where an end of a reference enters or
            // leaves the edit, and gives each strip the formula of its first
            // cell, also where a deletion clips a range by a different amount
            // in every cell. A leftward relative reference makes no cut, even
            // when its source is on another sheet.
            var ends = new[] { reference.First,reference.Second };
            bool leftward = ends.Any(p => p.ColumnType == ReferenceAxisType.Relative && p.ColumnValue < left);
            bool itself = reference.First == self && reference.Second == self;
            foreach (var p in ends) {
                if ((step.Vertical ? p.RowType : p.ColumnType) != ReferenceAxisType.Relative) continue;
                int offset = step.Vertical ? p.RowValue-top : p.ColumnValue-left;
                // The same reference counted the other way, past the end of the sheet: the row above, or the column on
                // the left. Excel looks for the edit there too in rows, but in columns cuts only where it passes the end.
                int near = offset > edge/2 ? offset-edge : offset < -edge/2 ? offset+edge : offset;
                if (!itself) reach = Math.Max(reach,step.Vertical ? near : offset);
                if (leftward) continue;
                Cut(offset);
                if (step.Vertical) {
                    Cut(near);
                    lowest = Math.Max(lowest,1-near); highest = Math.Min(highest,edge-near);
                } else if (offset > 0 && !together) cuts.Add(edge+1-offset);
            }
            // Below deleted rows, a running total such as SUM(B$1:B5) whose last row was deleted keeps to its own rows in every cell.
            if (here && step.Vertical && !step.Insert && !leftward && ends[0].RowType == ReferenceAxisType.Absolute && ends[1].RowType == ReferenceAxisType.Relative) {
                int before = top-ends[1].RowValue, end = Math.Min(bottom,step.Start+step.Size-1+before);
                for (int row = Math.Max(step.Start+step.Size,Math.Max(top,step.Start+before)); row <= end; row++) {
                    if (cuts.Count >= MaxRulePieces) throw ComplexRule();
                    cuts.Add(row);
                }
            }
        }
        // An insertion before the first row or column moves everything together.
        if (step.Insert && step.Start == 1) cuts.Clear();
        var groups = new Dictionary<string,(string[] patterns,List<FormulaRegion> areas)>();
        int count = 0;
        foreach (var area in areas)
            foreach (var (first,last,moved) in PartitionRule(area,here,step,cuts,reach)) {
                if (++count > MaxRulePieces) throw ComplexRule();
                // Exactly the data rows of an Excel table: the rule covers the rows directly below the headings too.
                var target = here && first == area.FirstRow+1 && refs.Tables.Any(t=>t.GrowsAbove(area)) ? moved with { FirstRow=moved.FirstRow-step.Size } : moved;
                // The first cell speaks for its strip. In rows, Excel lets it do so even when its own reference passes the
                // end of the sheet and the others do not: the row above row 1 then breaks the rule in the rows below it.
                int from = Math.Max(first,lowest), to = Math.Min(last,highest), cell = 2*(to-from+1) > last-first ? from : first;
                var (row,col) = step.Vertical ? (cell,area.FirstColumn+1) : (area.FirstRow+1,cell);
                var (toRow,toCol) = refs.Cell(sheet,row,col).Value;
                var patterns = texts.Select(text=>Relocate(refs.Formula(Relocate(text,top,left,row,col),sheet,row,col),toRow,toCol,1,1)).ToArray();
                string key = string.Join("\0",patterns);
                if (!groups.TryGetValue(key,out var group)) groups.Add(key,group=(patterns,new()));
                var parts = group.areas;
                if (parts.Count > 0 && parts[^1] is var prev &&
                    (step.Vertical ? prev.FirstColumn == target.FirstColumn && prev.LastColumn == target.LastColumn && prev.LastRow+1 == target.FirstRow :
                        prev.FirstRow == target.FirstRow && prev.LastRow == target.LastRow && prev.LastColumn+1 == target.FirstColumn))
                    parts[^1] = prev with { LastRow=target.LastRow,LastColumn=target.LastColumn };
                else parts.Add(target);
            }

        var output = new List<XElement>();
        foreach (var (patterns,pieces) in groups.Values) {
            int row = pieces.Min(a=>a.FirstRow)+1, col = pieces.Min(a=>a.FirstColumn)+1;
            var copy = new XElement(rule);
            string address = string.Join(" ",pieces.Select(RuleAddress));
            if (copy.Name.Namespace == Rule14) copy.Element(Xm+"sqref").Value = address;
            else copy.SetAttributeValue("sqref",address);
            if (output.Count > 0) {
                foreach (var uid in copy.DescendantsAndSelf().Attributes().Where(a=>a.Name.LocalName=="uid"))
                    uid.Value = Guid.NewGuid().ToString("B").ToUpperInvariant();
                foreach (var id in copy.Elements(Rule14+"cfRule").Attributes("id"))
                    id.Value = Guid.NewGuid().ToString("B").ToUpperInvariant();
            }
            var formulas = RuleFormulas(copy);
            for (int i=0; i<patterns.Length; i++)
                formulas[i].Value = (fields[i].Value.StartsWith('=') ? "=" : "") + Relocate(patterns[i],1,1,row,col);
            output.Add(copy);
        }
        return output;
    }

    static List<XElement> MoveRules(XElement rule,string sheet,ColumnReferences refs,List<ColumnReferences> edits) {
        if (rule.Descendants(S+"extLst").Any() || rule.Elements(S+"cfRule").Any(e=>(string)e.Attribute("type") is not ("expression" or "cellIs")))
            return AdjustFeatures(rule,sheet,refs) ? new() {rule} : new();
        try {
            var parts = new List<XElement> {rule};
            foreach (var edit in edits) {
                var next = new List<XElement>();
                foreach (var part in parts) {
                    next.AddRange(RuleParts(part,sheet,edit));
                    refs.Lost |= edit.Lost;
                    if (next.Count > MaxRulePieces) throw ComplexRule();
                }
                parts = next;
            }
            return parts;
        } catch (ParsingException) { throw ComplexRule(); }
    }

    // Excel saves a rule that reads another worksheet as an x14 record of its
    // own. Every other x14 record moves whole: an enhanced data bar must keep
    // its link to the standard rule, and its ID.
    static bool Divisible(XElement item) {
        if (item.Elements(Xm+"sqref").Count() != 1 || item.Attribute("sqref") != null ||
            item.Descendants(Xm+"f").Count() != 1 || item.Descendants().Any(e=>e.Name.LocalName=="extLst")) return false;
        if (item.Name == Rule14+"dataValidation")
            return (string)item.Attribute("type") == "custom" && item.Element(Rule14+"formula1")?.Element(Xm+"f") != null;
        var clause = item.Element(Rule14+"cfRule");
        return item.Name == Rule14+"conditionalFormatting" && item.Elements().Count() == 2 &&
            (string)clause?.Attribute("type") == "expression" && clause.Element(Xm+"f") != null &&
            clause.Attribute("priority") != null && clause.Attribute("id") != null;
    }

    static bool MoveRuleGroup(XElement node,string sheet,ColumnReferences refs,List<ColumnReferences> edits,bool alone = false) {
        int count = 0;
        bool split = false;
        foreach (var item in node.Elements().ToList()) {
            var parts = item.Name.Namespace != Rule14 || Divisible(item) ? MoveRules(item,sheet,refs,edits) :
                AdjustFeatures(item,sheet,refs) ? new() {item} : new();
            count += parts.Count;
            split |= parts.Count > 1;
            if (count > MaxRulePieces) throw ComplexRule();
            if (parts.Count != 1 || parts[0] != item) item.ReplaceWith(parts);
        }
        if (node.Name.LocalName == "dataValidations") node.SetAttributeValue("count",count);
        else if (split && alone) RenumberFormats(node.Descendants(Rule14+"cfRule").Where(c=>c.Attribute("priority") != null));
        return count != 0;
    }

    static void RenumberFormats(IEnumerable<XElement> rules) {
        int priority = 0;
        foreach (var cf in rules.OrderBy(c=>(int)c.Attribute("priority")))
            cf.SetAttributeValue("priority",++priority);
    }

    // Priorities belong to the sheet. Keep all the fragments of a rule
    // together in its former position, including when stopIfTrue is set.
    // Fragments share no cell. Beside x14 rules, which come later in the file
    // with numbers of their own, they can therefore share the rule's number.
    static void WriteFormats(XmlReader reader,XmlWriter writer,string sheet,ColumnReferences refs,
                             List<ColumnReferences> edits,bool extendedPriorities) {
        var formats = new List<XElement>();
        bool split = false;
        do {
            var block = (XElement)XNode.ReadFrom(reader);
            // Different formulas sharing a range may have different cuts.
            // Never let the reference offsets of one change another's pattern.
            var clauses = block.Elements(S+"cfRule").ToArray();
            if (clauses.Length > 1 && !block.Descendants(S+"extLst").Any() &&
                clauses.Length == block.Elements().Count() && !block.Attributes().Any(a=>a.Name.LocalName=="uid")) {
                foreach (var clause in clauses) {
                    var one = new XElement(block.Name,block.Attributes(),clause);
                    var parts = MoveRules(one,sheet,refs,edits);
                    split |= parts.Count > 1;
                    formats.AddRange(parts);
                }
            } else {
                var parts = MoveRules(block,sheet,refs,edits);
                split |= parts.Count > 1;
                formats.AddRange(parts);
            }
            if (formats.Count > MaxRulePieces) throw ComplexRule();
            while (reader.NodeType == XmlNodeType.Whitespace && reader.Read()) {}
        } while (reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == MainNs && reader.LocalName == "conditionalFormatting");
        if (split && !extendedPriorities) RenumberFormats(formats.SelectMany(f=>f.Elements(S+"cfRule")));
        foreach (var format in formats) format.WriteTo(writer);
    }
}
