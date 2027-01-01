using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using System.Xml;
using StatsDirect.Formulas;

public static partial class WorkbookIO {
    // SourceName is the name at Open, never the name from the previous Save. An
    // inserted sheet has no SourceName, even if its name used to belong to another
    // sheet. Validate identity before using the ordered list as a replacement.
    static bool TabsChanged(List<string> opened, List<WorksheetEdit> edits) {
        if (edits == null) return false;
        if (edits.Count == 0) throw new Exception("A workbook must keep a visible worksheet.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var edit in edits) {
            if (edit.SourceName != null && (!sources.Add(edit.SourceName) || !opened.Contains(edit.SourceName)))
                throw new Exception("A worksheet source is missing or duplicated.");
            if (!names.Add(edit.Name) || string.IsNullOrWhiteSpace(edit.Name) || edit.Name.Length > 31 ||
                edit.Name.Any(c => "[]:*?/\\".Contains(c) || char.IsControl(c)) ||
                edit.Name.StartsWith('\'') || edit.Name.EndsWith('\''))
                throw new Exception("Use a valid and unique worksheet name.");
        }
        return edits.Any(e => e.Name != e.SourceName) || !opened.SequenceEqual(edits.Select(e => e.Name));
    }

    // Names that differ here may be one to Excel: Maße and Masse are everywhere, S and ſ, m2 and m², か and カ on the Mac, æ and ae, œ and oe, þ and th on
    // Windows. It finds a workbook with two such worksheets in need of repair and gives the second another name, and a formula that names the second reads the
    // first from then on, or nothing. What either takes for one name the rule below takes for one, as in each of the 65 pairs that were tried on 30 December 2026
    // in version 16.118 for Mac and 16.0 (20625) for Windows (Tests/Fixtures/worksheet-names.json). Every tab counts, a hidden one and a chart too.
    // Left out are rare pairs that Windows alone takes for one: Greek letters with two accents, medieval letters, some signs of different scripts, and a sign
    // that is new to its table within a name (Ku₽rs and Kurs). At the end of a name that sign makes two names of them, for Excel too.
    static void CheckTabNames(string file) {
        using var zip = ZipFile.OpenRead(file);
        using var stream = Entry(zip, "xl/workbook.xml").Open();
        CheckTabNames(XDocument.Load(stream).Root.Elements(S + "sheets").Elements(S + "sheet").Select(s => (string)s.Attribute("name") ?? ""));
    }
    static void CheckTabNames(IEnumerable<string> names) {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in names) {
            var key = FoldedName(name);
            if (!seen.TryAdd(key, name))
                throw new InvalidDataException($"Excel may take the worksheet names {seen[key]} and {name} for the same name, and would then change formulas when it opens this workbook. Rename one of these worksheets, then save again.");
        }
    }

    static string FoldedName(string name) {
        var folded = new StringBuilder();
        foreach (var letter in name.Replace('㋊', '㋉').Normalize(NormalizationForm.FormKD).EnumerateRunes())
            if (!IsIgnored(letter.Value))
                folded.Append(letter.Value switch {
                    'ß' or 'ẞ' => "ss", 'æ' or 'Æ' => "ae", 'œ' or 'Œ' => "oe", 'þ' or 'Þ' => "th", 'և' => "եւ",
                    0x345 => "\u0345",                                                                                        // the iota below a Greek letter
                    (>= 0x3041 and <= 0x3096) or 0x309D or 0x309E => ((char)(letter.Value + 0x60)).ToString(),              // Hiragana as Katakana
                    _ => SignOnWindows(letter.Value) ?? Rune.ToLowerInvariant(Rune.ToUpperInvariant(letter)).ToString()
                });
        return folded.ToString();
    }
    // What Windows takes for one besides, as far as people put it on a tab: digits in circles, the last forms of Hebrew letters, long arrows, October and November
    // as one Japanese sign each (above), and all signs that are newer than its table: Team ⚽ and Team ⚾, Budget ➕ and Budget ➖, Kurs ₽ and Kurs ₿.
    static string SignOnWindows(int c) => c switch {
        0x24FF => "0", >= 0x2776 and <= 0x277E => $"{c - 0x2775}", >= 0x2780 and <= 0x2788 => $"{c - 0x277F}", >= 0x278A and <= 0x2792 => $"{c - 0x2789}", 0x2793 => "10",
        0x5DA or 0x5DD or 0x5DF or 0x5E3 or 0x5E5 => $"{(char)(c + 1)}", 0x5F0 => "\u05D5\u05D5", 0x5F1 => "\u05D5\u05D9", 0x5F2 => "\u05D9\u05D9",
        0x27F0 or 0x27F1 => "\u27F0", (>= 0x27F8 and <= 0x27FA) or 0x27FD => "\u27F8",
        0x58F or (>= 0x20B6 and <= 0x20B8) or (>= 0x20BB and <= 0x20C0) or (>= 0x23F4 and <= 0x23FF) or (>= 0x26BD and <= 0x26BF) or 0x2700 or (>= 0x2795 and <= 0x2797) or
            0x27B0 or 0x27BF or (>= 0x2B4D and <= 0x2B4F) or (>= 0x2B5A and <= 0x2B73) or (>= 0x2B76 and <= 0x2B95) or (>= 0x2B97 and <= 0x2BFF) => "\uFFFF",
        _ => null
    };
    // Characters without a shape of their own (Default_Ignorable_Code_Point): the soft hyphen, joiners, marks of direction, variation selectors.
    static bool IsIgnored(int c) => c is 0xAD or 0x34F or 0x61C or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or (>= 0x180B and <= 0x180F) or (>= 0x200B and <= 0x200F) or
        (>= 0x202A and <= 0x202E) or (>= 0x2060 and <= 0x206F) or 0x3164 or (>= 0xFE00 and <= 0xFE0F) or 0xFEFF or 0xFFA0 or (>= 0xFFF0 and <= 0xFFF8) or
        (>= 0x1BCA0 and <= 0x1BCA3) or (>= 0x1D173 and <= 0x1D17A) or (>= 0xE0000 and <= 0xE0FFF);

    // Excel for Mac 16.118 closes when it works out the IRR of several ranges at once, such as =SUM(IRR(OFFSET(A1:A9,{0,1},0))), and it works out every formula
    // of a workbook that was changed here. The page does not take such a formula (Grid/formula-entry.mjs). One that a file brought stays as it is, and the
    // app names its cell after the save. The first such cell of the file, or null.
    static string SeveralRates(string file) {
        using var zip = ZipFile.OpenRead(file);
        var calculation = new CalculationInfo();
        var package = new Package(zip, true, null, calculation);
        var entry = new FormulaEntry(package.Sheets.Select(s => s.Name), calculation.Names.Select(n => (n.Name, n.Formula, n.Sheet)));
        // A formula with none of them in its own text may use a name that has one, or call one that is a function with one.
        bool ofNames = calculation.Names.Any(n => n.Formula.Contains("IRR", StringComparison.OrdinalIgnoreCase));
        foreach (var sheet in package.Sheets) {
            using var stream = Entry(zip, sheet.Entry).Open();
            using var reader = XmlReader.Create(stream);
            string cell = null;
            while (reader.Read()) {
                if (reader.NodeType != XmlNodeType.Element || reader.NamespaceURI != MainNs) continue;
                if (reader.LocalName == "c") cell = reader.GetAttribute("r");
                else if (reader.LocalName == "f" && reader.ReadElementContentAsString() is var text && (ofNames || text.Contains("IRR", StringComparison.OrdinalIgnoreCase)) &&
                    entry.SeveralRates(PlainSpelling(text), sheet.Name)) return sheet.Name + "!" + cell;
            }
        }
        return null;
    }

    static void RewriteTabs(ZipArchive source, Package package, XDocument book, XDocument relationships,
                            XDocument types, List<WorksheetEdit> edits, Dictionary<string, XDocument> created,
                            HashSet<string> removed) {
        if (package.StructureProtected) throw new Exception("The workbook structure is protected. Unlock it in Excel first.");
        var list = book.Root.Element(S + "sheets");
        var old = list.Elements(S + "sheet").ToList();
        if (old.Count != package.Sheets.Count)
            throw new Exception("This workbook also has non-worksheet tabs. Make tab changes in Excel.");
        if (book.Descendants(S + "customWorkbookView").Any())
            throw new Exception("This workbook has custom views. Make tab changes in Excel.");
        var next = new List<XElement>();
        int id = old.Max(s => (int)s.Attribute("sheetId"));
        foreach (var edit in edits) {
            if (edit.SourceName != null) {
                var tab = old.Single(s => (string)s.Attribute("name") == edit.SourceName);
                next.Add(tab);
                continue;
            }
            string part, rid;
            do {
                id = checked(id + 1);
                part = $"xl/worksheets/sheet{id}.xml";
                rid = "rIdSheet" + id;
            } while (Entry(source, part) != null || relationships.Root.Elements().Any(r => (string)r.Attribute("Id") == rid));
            next.Add(new XElement(S + "sheet", new XAttribute("name", edit.Name),
                new XAttribute("sheetId", id), new XAttribute(Rel + "id", rid)));
            relationships.Root.Add(new XElement(PackageRel + "Relationship", new XAttribute("Id", rid),
                new XAttribute("Type", Rel.NamespaceName + "/worksheet"), new XAttribute("Target", part.Substring(3))));
            types.Root.Add(new XElement(types.Root.Name.Namespace + "Override", new XAttribute("PartName", "/" + part),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")));
            created.Add(part, new XDocument(new XElement(S + "worksheet", new XElement(S + "sheetData"))));
        }
        int firstVisible = next.FindIndex(s => (string)s.Attribute("state") is not ("hidden" or "veryHidden"));
        if (firstVisible < 0) throw new Exception("Keep at least one visible worksheet.");
        var gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tab in old.Except(next)) {
            var info = package.Sheets[old.IndexOf(tab)];
            if (info.Hidden) throw new Exception($"Worksheet '{info.Name}' is hidden. Delete it in Excel.");
            // Slicers and other worksheets can share the cache of a PivotTable.
            if (PartRelations(source, info.Entry).Any(r => r.type.EndsWith("/pivotTable") || r.type.EndsWith("/slicer") || r.type.EndsWith("/timeline")))
                throw new Exception($"Worksheet '{info.Name}' contains a PivotTable or slicer. Delete it in Excel.");
            gone.Add(info.Entry);
            relationships.Root.Elements().Where(e => (string)e.Attribute("Id") == (string)tab.Attribute(Rel + "id")).Remove();
        }
        // Its comments, tables, drawings and printer settings go with a worksheet, unless something that stays uses them too.
        if (gone.Count > 0) {
            var used = PartsUsedBy(source, "", gone);
            foreach (string part in gone.SelectMany(sheet => PartsUsedBy(source, sheet)).Where(part => !used.Contains(part))) {
                removed.Add(part);
                removed.Add(RelationsPart(part));
            }
            types.Root.Elements().Where(e => (string)e.Attribute("PartName") is string part && removed.Contains(part.TrimStart('/'))).Remove();
        }
        // A defined name with local scope refers to the zero-based tab index, not
        // sheetId. Preserve both its scope and the identity of the active tab.
        foreach (var name in book.Descendants(S + "definedName").Where(n => n.Attribute("localSheetId") != null).ToList()) {
            int index = next.IndexOf(old[(int)name.Attribute("localSheetId")]);
            if (index < 0) name.Remove(); else name.SetAttributeValue("localSheetId", index);
        }
        foreach (var view in book.Descendants(S + "workbookView")) {
            foreach (var key in new[] { "activeTab", "firstSheet" }) {
                int index = (int?)view.Attribute(key) ?? 0;
                int updated = index >= 0 && index < old.Count ? next.IndexOf(old[index]) : -1;
                view.SetAttributeValue(key, updated >= 0 ? updated : firstVisible);
            }
        }
        for (int i = 0; i < edits.Count; i++) next[i].SetAttributeValue("name", edits[i].Name);
        list.ReplaceNodes(next);
    }
}
