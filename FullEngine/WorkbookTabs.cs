using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;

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

    // The long ſ is a letter of its own to Excel for Windows, and here, and an s to Excel for Mac. A workbook with the worksheets S and ſ
    // needs a repair there, after which =ſ!A1 reads S!A1 (30 December 2026). Every tab counts, a hidden one and a chart too.
    static void CheckTabNames(string file) {
        using var zip = ZipFile.OpenRead(file);
        using var stream = Entry(zip, "xl/workbook.xml").Open();
        CheckTabNames(XDocument.Load(stream).Root.Elements(S + "sheets").Elements(S + "sheet").Select(s => (string)s.Attribute("name") ?? ""));
    }
    static void CheckTabNames(IEnumerable<string> names) {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in names) {
            // One letter for one: ß is not ss, Straße and Strasse are two names in both.
            var key = string.Concat(name.Normalize().Replace('ſ', 's').Replace('ẛ', 'ṡ').EnumerateRunes().Select(r => Rune.ToLowerInvariant(Rune.ToUpperInvariant(r)).ToString()));
            if (!seen.TryAdd(key, name))
                throw new InvalidDataException($"Excel for Mac takes the worksheet names {seen[key]} and {name} for the same name, and would change formulas when it opens this workbook. Rename one of these worksheets, then save again.");
        }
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
