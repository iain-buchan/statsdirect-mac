using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

public static partial class WorkbookIO {
    const string MetadataContent = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheetMetadata+xml";
    const string DynamicUri = "{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}";
    static readonly XNamespace Xda = "http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray";

    // Cell metadata (cm) indexes workbook-wide records. Never assign a constant
    // index to a pre-existing workbook or infer ownership from function spelling.
    static bool BindDynamicMetadata(IEnumerable<SheetData> sheets, Func<int> index) {
        int cm = 0;
        foreach (var col in sheets.SelectMany(s => s.Columns.Values)) {
            if (col.Dynamic == null) continue;
            if (cm == 0) cm = index();
            col.DynamicMetadata = cm;
        }
        return cm != 0;
    }
    static XElement DynamicType(XNamespace ns) => new(ns + "Override",
        new XAttribute("PartName", "/xl/metadata.xml"), new XAttribute("ContentType", MetadataContent));

    static XElement DynamicLink(string id) => new(PackageRel + "Relationship", new XAttribute("Id", id),
        new XAttribute("Type", Rel.NamespaceName + "/sheetMetadata"), new XAttribute("Target", "metadata.xml"));

    static XElement NewDynamicMetadata() {
        var root = new XElement(S+"metadata");
        AppendDynamicMetadata(root);
        return root;
    }
    static InvalidDataException InvalidArrayMetadata() =>
        new("This workbook has missing or ambiguous cell metadata. Check its array formulas in Excel before saving.");

    // Append to an unrelated metadata catalogue without moving an existing
    // record. Section order matters, in particular when valueMetadata is present.
    static int AppendDynamicMetadata(XElement root) {
        if (root.Name != S+"metadata" ||
            root.Elements(S+"futureMetadata").Any(f => (string)f.Attribute("name") == "XLDAPR"))
            throw InvalidArrayMetadata();
        XElement Section(string name, string child, params string[] before) {
            var existing = root.Elements(S+name).ToList();
            if (existing.Count > 1) throw InvalidArrayMetadata();
            if (existing.Count == 1) {
                var section = existing[0];
                if (section.Elements().Any(e => e.Name != S+child) ||
                    section.Attribute("count") != null && (int?)section.Attribute("count") != section.Elements().Count())
                    throw InvalidArrayMetadata();
                return section;
            }
            var added = new XElement(S+name);
            var next = root.Elements().FirstOrDefault(e => before.Contains(e.Name.LocalName));
            if (next == null) root.Add(added); else next.AddBeforeSelf(added);
            return added;
        }
        var types = Section("metadataTypes","metadataType","metadataStrings","mdxMetadata","futureMetadata","cellMetadata","valueMetadata","extLst");
        if (types.Elements().Any(t => (string)t.Attribute("name") == "XLDAPR")) throw InvalidArrayMetadata();
        var cells = Section("cellMetadata","bk","valueMetadata","extLst");
        var type = new XElement(S+"metadataType", new XAttribute("name","XLDAPR"), new XAttribute("minSupportedVersion","120000"));
        foreach (string flag in new[] {"copy","pasteAll","pasteValues","merge","splitFirst","rowColShift",
                                       "clearFormats","clearComments","assign","coerce","cellMeta"})
            type.Add(new XAttribute(flag,1));
        int typeIndex = types.Elements().Count()+1;
        // A dangling type reference must never start resolving as a spill.
        if (cells.Descendants(S+"rc").Any(rc => (int?)rc.Attribute("t") >= typeIndex))
            throw InvalidArrayMetadata();
        types.Add(type);
        types.SetAttributeValue("count",typeIndex);
        var ext = new XElement(S+"ext", new XAttribute("uri",DynamicUri),
            new XElement(Xda+"dynamicArrayProperties", new XAttribute(XNamespace.Xmlns+"xda",Xda.NamespaceName),
                new XAttribute("fDynamic",1), new XAttribute("fCollapsed",0)));
        cells.AddBeforeSelf(new XElement(S+"futureMetadata", new XAttribute("name","XLDAPR"), new XAttribute("count",1),
            new XElement(S+"bk",new XElement(S+"extLst",ext))));
        cells.Add(new XElement(S+"bk", new XElement(S+"rc", new XAttribute("t",typeIndex), new XAttribute("v",0))));
        int index = cells.Elements().Count();
        cells.SetAttributeValue("count",index);
        return index;
    }

    // Reuse an unambiguous dynamic record when available. The same replacements
    // dictionary is also used for removing calcChain, so neither change is lost.
    static int EnsureDynamicMetadata(ZipArchive source, Dictionary<string,XDocument> replaced, out bool appended) {
        const string relPath = "xl/_rels/workbook.xml.rels", typesPath = "[Content_Types].xml";
        var rels = replaced.GetValueOrDefault(relPath) ?? ReadXml(source, relPath);
        var types = replaced.GetValueOrDefault(typesPath) ?? ReadXml(source, typesPath);
        var links = rels.Root.Elements(PackageRel+"Relationship")
            .Where(r => (string)r.Attribute("Type") == Rel.NamespaceName + "/sheetMetadata").ToArray();
        appended = true;
        if (links.Length == 0) {
            if (Entry(source, "xl/metadata.xml") != null || types.Root.Elements().Any(e =>
                string.Equals((string)e.Attribute("PartName"), "/xl/metadata.xml", StringComparison.OrdinalIgnoreCase)
                || (string)e.Attribute("ContentType") == MetadataContent))
                throw InvalidArrayMetadata();
            string id = "rIdStatsDirectArrays";
            var ids = rels.Root.Elements().Select(r => (string)r.Attribute("Id")).ToHashSet();
            for (int i = 1; ids.Contains(id); i++) id = "rIdStatsDirectArrays"+i.ToString(CultureInfo.InvariantCulture);
            rels.Root.Add(DynamicLink(id));
            types.Root.Add(DynamicType(types.Root.Name.Namespace));
            replaced[relPath] = rels;
            replaced[typesPath] = types;
            replaced["xl/metadata.xml"] = new XDocument(NewDynamicMetadata());
            return 1;
        }
        if (links.Length != 1 || (string)links[0].Attribute("TargetMode") is not (null or "Internal") ||
            (string)links[0].Attribute("Target") is not string target || target.Length == 0 ||
            target.StartsWith("//",StringComparison.Ordinal) || target.IndexOfAny([':', '\\', '?', '#']) >= 0)
            throw InvalidArrayMetadata();
        string path = ResolveTarget(target);
        var overrides = types.Root.Elements().Where(e =>
            string.Equals((string)e.Attribute("PartName"), "/"+path, StringComparison.OrdinalIgnoreCase)).ToList();
        if (overrides.Count != 1 || (string)overrides[0].Attribute("ContentType") != MetadataContent)
            throw InvalidArrayMetadata();
        int index = Array.FindIndex(ReadArrayMetadata(source, rels.Root), flag => flag == true);
        if (index >= 0) { appended = false; return index + 1; }
        var entries = source.Entries.Where(e => string.Equals(e.FullName,path,StringComparison.OrdinalIgnoreCase)).ToArray();
        if (entries.Length != 1 || entries[0].Length > 4 * 1024 * 1024) throw InvalidArrayMetadata();
        using var stream = entries[0].Open();
        using var reader = XmlReader.Create(stream,new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4*1024*1024 });
        var document = XDocument.Load(reader);
        int cm = AppendDynamicMetadata(document.Root);
        using var buffer = new MemoryStream();
        SavePart(document, buffer);
        if (buffer.Length > 4 * 1024 * 1024) throw InvalidArrayMetadata();
        replaced[path] = document;
        return cm;
    }

    // A prior rectangle cannot transfer ownership of an overlapping formula
    // when one of the two anchors is edited. Check spans, not individual cells,
    // so an enormous sparse result does not require an enormous allocation.
    static void CheckArrayOwnership(List<FormulaRegion> regions) {
        if (regions.Any(r => r.ArrayKind == "dynamic") && !AreApart(regions)) throw InvalidArrayMetadata();
    }
    // Whether no two of the ranges share a cell.
    static bool AreApart(List<FormulaRegion> regions) {
        if (regions.Count < 2) return true;
        var endRows = new PriorityQueue<(int first, int last),int>();
        var active = new SortedSet<(int first, int last)>();
        foreach (var area in regions.OrderBy(a => a.FirstRow)) {
            while (endRows.TryPeek(out var ended, out int row) && row < area.FirstRow) {
                active.Remove(ended);
                endRows.Dequeue();
            }
            // One-based here so default((int,int)) sorts before every interval.
            var span = (first: area.FirstColumn+1, last: area.LastColumn+1);
            var previous = active.GetViewBetween((0,0), (span.last,MaxCols)).Max;
            if (previous.last >= span.first) return false;
            active.Add(span);
            endRows.Enqueue(span, area.LastRow);
        }
        return true;
    }

    static bool DynamicFormula(XmlReader f, int row, int col) {
        if (f.NamespaceURI != MainNs || f.GetAttribute("t") != "array" ||
            FormulaResultRegion(f.GetAttribute("ref")) is not { } range || range.FirstRow != row || range.FirstColumn != col)
            return false;
        int flags = 0;
        foreach (string key in new[] {"aca","ca"}) {
            if (f.GetAttribute(key) is not string value) continue;
            if (value is not ("1" or "0" or "true" or "false")) return false;
            flags++;
        }
        return f.AttributeCount == 2 + flags;
    }
}
