using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

public static partial class WorkbookIO {
    // Embedded diagrams are data, never formulas. Workbook-scoped, hidden names are the
    // only source of coordinates. In particular a missing name is not repaired using the
    // last known location, even when the worksheet name and heading still match.
    const string GraphPart = "customXml/statsdirect-graphical-models.xml";
    const string GraphRels = "xl/_rels/workbook.xml.rels";
    const string GraphRelType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXml";
    const int GraphLimit = 4 * 1024 * 1024;
    static readonly XName GraphRoot = XName.Get("models", "urn:statsdirect:graphical-models:1");
    static readonly XNamespace GraphTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
    public sealed record GraphicalAnchor(string Sheet, int Row, string Column);
    sealed record GraphicalAttachment(JsonElement Models, Dictionary<string, GraphicalAnchor> Anchors, string Warning = null, string PartName = null);

    static InvalidDataException InvalidGraph() => new("The graphical models in this workbook are invalid or unsupported. The original workbook has not been replaced.");

    static bool GraphAnchorName(string name) => Regex.IsMatch(name ?? "", @"\A_SDGM_[0-9a-f]{32}\z");

    // The editor validates the graph itself. Check the container and the ownership of
    // every name here, before introducing any name into the Excel package.
    static HashSet<string> GraphNames(JsonElement payload, bool deleting = false) {
        var ids = new HashSet<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (payload.GetProperty("format").GetString() != "StatsDirect-Workbook-DAG" ||
            payload.GetProperty("version").GetInt32() != 1) throw InvalidGraph();
        var models = payload.GetProperty("models");
        if (models.GetArrayLength() > 32) throw InvalidGraph();
        foreach (var model in models.EnumerateArray()) {
            var id = model.GetProperty("id").GetString();
            if (!Regex.IsMatch(id ?? "", @"\A[0-9a-f]{32}\z") || !ids.Add(id)) throw InvalidGraph();
            var diagram = model.GetProperty("diagram");
            if (diagram.GetProperty("format").GetString() != "StatsDirect-DAG" ||
                diagram.GetProperty("version").GetInt32() != 1 ||
                diagram.GetProperty("nodes").GetArrayLength() > 80 ||
                diagram.GetProperty("edges").GetArrayLength() > 400) throw InvalidGraph();
            var eligible = new HashSet<string>();
            foreach (var node in diagram.GetProperty("nodes").EnumerateArray()) {
                if (node.GetProperty("link").ValueKind == JsonValueKind.Object && !node.GetProperty("hidden").GetBoolean())
                    eligible.Add(node.GetProperty("id").GetString());
            }
            foreach (var prop in model.GetProperty("anchors").EnumerateObject()) {
                var name = prop.Value.GetString();
                if (!eligible.Remove(prop.Name) || !GraphAnchorName(name) || !names.Add(name)) throw InvalidGraph();
            }
        }
        var active = payload.GetProperty("active").GetString();
        if (!ids.Contains(active) && !(deleting && ids.Count == 0 && active == "")) throw InvalidGraph();
        return names;
    }

    // Excel rewrites the part name to customXml/itemN.xml. Only inspect local package
    // entries with that exact shape. The item number, its order and itemProps are not
    // proof of ownership: other applications may store their own XML next to ours.
    static readonly Regex GraphItem = new(@"\AcustomXml/item[1-9][0-9]*\.xml\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static bool GraphCandidate(ZipArchiveEntry entry) {
        if (string.Equals(entry.FullName,GraphPart,StringComparison.OrdinalIgnoreCase)) return true;
        if (!GraphItem.IsMatch(entry.FullName)) return false;
        try {
            using var input = entry.Open();
            using var xml = XmlReader.Create(input, new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 65536
            });
            return xml.MoveToContent() == XmlNodeType.Element &&
                xml.NamespaceURI.StartsWith("urn:statsdirect:graphical-models:",StringComparison.Ordinal);
        } catch (XmlException) {
            // A foreign item may be unreadable. Never evaluate a DTD or resolve an entity.
            return false;
        }
    }

    static bool GraphTarget(XElement rel, string part) {
        var target = (string)rel.Attribute("Target");
        return string.Equals(target, "../"+part, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(target, "/"+part, StringComparison.OrdinalIgnoreCase);
    }

    static bool GraphCell(GraphicalAnchor a) => a != null && !string.IsNullOrEmpty(a.Sheet) &&
        a.Sheet.IndexOfAny(new[] { '[', ']', ':', '\\', '/', '?', '*' }) < 0 &&
        a.Row >= 1 && a.Row <= MaxRows && Regex.IsMatch(a.Column ?? "", @"\A[A-Z]{1,3}\z") &&
        ParseAddress(a.Column + "1").col <= MaxCols;

    // Accept a single local absolute A1 reference only, with Excel's apostrophe escaping.
    static GraphicalAnchor GraphReference(XElement name, Package package) {
        if (!GraphHidden(name) || name.HasElements || name.Value.Length > 256) return null;
        var m = Regex.Match(name.Value, @"\A(?:'((?:[^']|'')+)'|([\p{L}\p{Nd}_.]+))!\$([A-Za-z]{1,3})\$([1-9][0-9]{0,6})\z");
        if (!m.Success) return null;
        var sheet = m.Groups[1].Success ? m.Groups[1].Value.Replace("''", "'") : m.Groups[2].Value;
        var sheets = package.Sheets.Where(s => string.Equals(s.Name, sheet, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        if (sheets.Count != 1 || sheets[0].Hidden) return null;
        var anchor = new GraphicalAnchor(sheets[0].Name, int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture), m.Groups[3].Value.ToUpperInvariant());
        return GraphCell(anchor) ? anchor : null;
    }
    static bool GraphHidden(XElement e) => e.Attribute("localSheetId") == null && (string)e.Attribute("hidden") is "1" or "true";

    static GraphicalAttachment ReadGraphicalModels(ZipArchive zip, Package package) {
        try {
            var rels = ReadXml(zip, GraphRels).Root.Elements(PackageRel+"Relationship").ToList();
            var part = zip.Entries.SingleOrDefault(GraphCandidate);
            if (part == null) {
                // Office may remove every custom XML part and relationship but leave
                // hidden model names. These are evidence of a lost model, not its contents.
                if (package.HasGraphAnchors || rels.Any(r => GraphTarget(r,GraphPart)))
                    return new(default, null, "The graphical models are missing or unreadable. Try an earlier copy of this workbook.");
                return null;
            }
            // A local, internal workbook relationship is required even if a ZIP member
            // has the right namespace. External, duplicate and traversing targets are invalid.
            var rel = rels.SingleOrDefault(r => GraphTarget(r,part.FullName));
            if (part.Length > 6 * 1024 * 1024 ||
                zip.Entries.Count(e => string.Equals(e.FullName, part.FullName, StringComparison.OrdinalIgnoreCase)) != 1 ||
                (string)rel?.Attribute("Type") != GraphRelType || (string)rel.Attribute("TargetMode") is not (null or "Internal"))
                throw InvalidGraph();
            using var input = part.Open();
            using var xml = XmlReader.Create(input, new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 6 * 1024 * 1024
            });
            var root = XDocument.Load(xml).Root;
            if (root?.Name != GraphRoot || root.HasElements) throw InvalidGraph();
            var bytes = Convert.FromBase64String(root.Value);
            if (bytes.Length > GraphLimit) throw InvalidGraph();
            var data = JsonSerializer.Deserialize<JsonElement>(bytes, new JsonSerializerOptions { AllowDuplicateProperties = false, MaxDepth = 20 });
            var wanted = GraphNames(data);
            var anchors = new Dictionary<string, GraphicalAnchor>();
            var defined = ReadXml(zip, "xl/workbook.xml").Root.Elements(S+"definedNames").Elements(S+"definedName");
            foreach (var group in defined.GroupBy(e => (string)e.Attribute("name") ?? "", StringComparer.OrdinalIgnoreCase)) {
                if (!wanted.TryGetValue(group.Key, out var name) || group.Count() != 1) continue;
                var anchor = GraphReference(group.First(), package);
                if (anchor != null) anchors.Add(name, anchor);
            }
            return new(data, anchors, PartName:part.FullName);
        } catch (Exception ex) when (ex is InvalidDataException or FormatException or JsonException or XmlException
            or InvalidOperationException or KeyNotFoundException or ArgumentException or OverflowException) {
            return new(default, null, "The embedded graphical models could not be read. They are preserved with this workbook.");
        }
    }

    // Operate only on the staged package, before the normal permission and replacement checks.
    static void WriteGraphicalModels(string path, JsonElement models, Dictionary<string, GraphicalAnchor> anchors) {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(models, new JsonSerializerOptions {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        if (bytes.Length > GraphLimit) throw new InvalidDataException("The graphical models exceed 4 MiB.");
        var wanted = GraphNames(models, deleting:true);
        bool remove = models.GetProperty("models").GetArrayLength() == 0;
        anchors ??= new();
        // Probe in read mode: opening a large foreign item in update mode would
        // decompress the entire entry just to inspect its root.
        Package package;
        GraphicalAttachment previous;
        using (var source = ZipFile.OpenRead(path)) {
            package = new Package(source,true);
            previous = ReadGraphicalModels(source, package);
        }
        if (previous?.Warning != null) throw InvalidGraph();
        if (remove && previous == null) return;
        var part = previous?.PartName ?? GraphPart;
        using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
        var owned = previous == null ? new HashSet<string>() : GraphNames(previous.Models);
        var book = ReadXml(zip, "xl/workbook.xml");
        var definitions = book.Root.Element(S+"definedNames");
        if (definitions == null && anchors.Count > 0) {
            definitions = new XElement(S+"definedNames");
            var before = book.Root.Elements().Last(e => e.Name == S+"sheets" || e.Name == S+"functionGroups" || e.Name == S+"externalReferences");
            before.AddAfterSelf(definitions);
        }
        if (definitions != null) {
            var defined = definitions.Elements(S+"definedName")
                .ToLookup(e => (string)e.Attribute("name") ?? "",StringComparer.OrdinalIgnoreCase);
            foreach (var group in defined) {
                var name = group.Key;
                if (owned.Contains(name) && group.Count() == 1 && GraphHidden(group.First())) {
                    group.First().Remove();
                } else if (wanted.TryGetValue(name,out var canonical) && (!owned.Contains(name) || anchors.ContainsKey(canonical))) {
                    // Existing local, visible or ambiguous names are not ours to replace. Keep
                    // them unresolved through unrelated edits; refuse a conflicting new link.
                    throw new InvalidDataException("A graphical model name conflicts with an existing Excel name.");
                }
            }
            foreach (var (name,a) in anchors) {
                if (!wanted.TryGetValue(name,out var canonical) || canonical != name || !GraphCell(a) ||
                    !package.Sheets.Any(s => s.Name == a.Sheet && !s.Hidden)) throw InvalidGraph();
                var formula = "'" + a.Sheet.Replace("'","''") + "'!$" + a.Column + "$" + a.Row.ToString(CultureInfo.InvariantCulture);
                definitions.Add(new XElement(S+"definedName", new XAttribute("name",name), new XAttribute("hidden","1"), formula));
            }
            if (!definitions.HasElements) definitions.Remove();
        }
        void Put(string part, XDocument doc) {
            Entry(zip,part)?.Delete();
            using var stream = zip.CreateEntry(part, CompressionLevel.Optimal).Open();
            SavePart(doc,stream);
        }
        Put("xl/workbook.xml",book);
        if (previous == null || remove) {
            var rels = ReadXml(zip, GraphRels);
            var types = ReadXml(zip, "[Content_Types].xml");
            var links = rels.Root.Elements(PackageRel+"Relationship");
            types.Root.Elements(GraphTypes+"Override").Where(e =>
                string.Equals((string)e.Attribute("PartName"),"/"+part,StringComparison.OrdinalIgnoreCase)).Remove();
            if (remove) {
                links.Single(r => GraphTarget(r,part)).Remove();
                Entry(zip,"customXml/_rels/" + Path.GetFileName(part) + ".rels")?.Delete();
                Entry(zip,part).Delete();
            } else {
                var used = links.Select(e => (string)e.Attribute("Id")).ToHashSet();
                int i = 1;
                while (used.Contains("rId" + i)) i++;
                rels.Root.Add(new XElement(PackageRel+"Relationship", new XAttribute("Id","rId"+i),
                    new XAttribute("Type",GraphRelType), new XAttribute("Target","../"+part)));
                types.Root.Add(new XElement(GraphTypes+"Override", new XAttribute("PartName","/"+part), new XAttribute("ContentType","application/xml")));
            }
            Put(GraphRels,rels);
            Put("[Content_Types].xml",types);
        }
        // Retain Excel's actual name, relationships, item properties and content type.
        if (!remove) Put(part,new XDocument(new XElement(GraphRoot,Convert.ToBase64String(bytes))));
    }
}
