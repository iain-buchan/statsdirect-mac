using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

public static partial class WorkbookIO {
    // Legacy Excel comments ("notes") have separate text and VML display parts.
    // Threaded conversations and non-note shapes must not become editable notes.
    static string NoteText(XElement note) => Unescape(string.Concat(note.Descendants(S + "t").Select(t => t.Value)));
    static IEnumerable<(string address, XElement shape)> NoteShapes(XDocument drawing) {
        if (drawing == null) yield break;
        foreach (var shape in drawing.Descendants(Vml + "shape")) {
            var data = shape.Element(VmlExcel + "ClientData");
            if ((string)data?.Attribute("ObjectType") != "Note" ||
                !int.TryParse(data.Element(VmlExcel + "Row")?.Value, out int r) || r < 0 || r >= MaxRows ||
                !int.TryParse(data.Element(VmlExcel + "Column")?.Value, out int c) || c < 0 || c >= MaxCols) continue;
            yield return (ColumnName(c + 1) + (r + 1).ToString(CultureInfo.InvariantCulture), shape);
        }
    }

    // A worksheet can have a second drawing of this kind, with the pictures of its page header and footer. The one for comments and
    // controls is named by the worksheet itself.
    static string NoteDrawing(ZipArchive source, string part, bool search) {
        var drawings = PartLinks(source, part).Where(l => l.type.EndsWith("/vmlDrawing")).ToList();
        foreach (var link in drawings) if (NoteShapes(ReadXml(source, link.part)).Any()) return link.part;
        if (!search || drawings.Count == 0) return null;
        using var stream = Entry(source, part).Open();
        using var reader = XmlReader.Create(stream);
        while (reader.Read()) {
            if (reader.NodeType != XmlNodeType.Element || reader.NamespaceURI != MainNs || reader.LocalName != "legacyDrawing") continue;
            string id = reader.GetAttribute("id", Rel.NamespaceName);
            return drawings.FirstOrDefault(l => l.id == id).part;
        }
        return null;
    }

    static List<CellNote> ReadNotes(ZipArchive source, string part) {
        var links = PartRelations(source, part).ToList();
        if (links.Any(r => r.type.EndsWith("/threadedComment"))) return null;
        string path = links.FirstOrDefault(r => r.type.EndsWith("/comments")).part;
        if (path == null) return null;
        string vml = NoteDrawing(source, part, false);
        var shown = NoteShapes(vml == null ? null : ReadXml(source, vml)).Where(p =>
            p.shape.Element(VmlExcel + "ClientData")?.Element(VmlExcel + "Visible") is XElement visible
                ? visible.Value.Trim() is "" or "1" or "True" or "true" or "t"
                : ((string)p.shape.Attribute("style") ?? "").Replace(" ", "").Contains("visibility:visible", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.address).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var notes = new List<CellNote>();
        foreach (var note in ReadXml(source, path).Descendants(S + "comment")) {
            string address = (string)note.Attribute("ref") ?? "";
            var (r, c) = ParseAddress(address);
            if (c > 0 && c <= MaxCols && r > 0 && r <= MaxRows) notes.Add(new(c - 1, r - 1, NoteText(note), shown.Contains(address)));
        }
        return notes.Count == 0 ? null : notes;
    }

    static string EditNotes(ZipArchive source, Dictionary<string,XDocument> changes, string part, List<CellNote> edits) {
        var links = PartRelations(source, part).ToList();
        if (links.Any(r => r.type.EndsWith("/threadedComment")))
            throw new Exception("This sheet has threaded comments. Edit its notes in Excel.");
        string comments = links.SingleOrDefault(r => r.type.EndsWith("/comments")).part;
        string vml = NoteDrawing(source, part, true);
        string relPath = RelationsPart(part);
        var rels = Entry(source, relPath) != null ? ReadXml(source, relPath) : new XDocument(new XElement(PackageRel + "Relationships"));
        var types = changes.GetValueOrDefault("[Content_Types].xml") ?? ReadXml(source, "[Content_Types].xml");
        string AddPart(string stem, string extension, string type, string content, out string entry) {
            string id;
            int n = 0;
            do {
                entry = stem + (++n) + extension;
                id = "rId" + type + n;
            } while (Entry(source, entry) != null || changes.ContainsKey(entry) || rels.Root.Elements().Any(e => (string)e.Attribute("Id") == id));
            rels.Root.Add(new XElement(PackageRel + "Relationship", new XAttribute("Id", id),
                new XAttribute("Type", Rel.NamespaceName + "/" + type), new XAttribute("Target", "/" + entry)));
            types.Root.Add(new XElement(types.Root.Name.Namespace + "Override", new XAttribute("PartName", "/" + entry),
                new XAttribute("ContentType", content)));
            changes[relPath] = rels; changes["[Content_Types].xml"] = types;
            return id;
        }
        XDocument textPart, drawing;
        string drawingId = null;
        if (comments == null) {
            AddPart("xl/comments", ".xml", "comments", "application/vnd.openxmlformats-officedocument.spreadsheetml.comments+xml", out comments);
            textPart = new XDocument(new XElement(S+"comments", new XElement(S+"authors"), new XElement(S+"commentList")));
        } else textPart = ReadXml(source, comments);
        if (vml == null) {
            drawingId = AddPart("xl/drawings/vmlDrawing", ".vml", "vmlDrawing", "application/vnd.openxmlformats-officedocument.vmlDrawing", out vml);
            drawing = new XDocument(new XElement("xml", new XAttribute(XNamespace.Xmlns + "v", Vml.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "x", VmlExcel.NamespaceName), new XAttribute(XNamespace.Xmlns + "o", Office.NamespaceName)));
        } else drawing = ReadXml(source, vml);
        if (changes.ContainsKey(comments) || changes.ContainsKey(vml))
            throw new Exception("These worksheets share a comments part. Edit their notes in Excel.");
        changes[comments] = textPart;
        changes[vml] = drawing;
        var authors = textPart.Root.Element(S+"authors");
        var notes = textPart.Root.Element(S+"commentList");
        if (authors == null || notes == null) throw new Exception("The worksheet notes are incomplete. Repair them in Excel first.");
        var known = notes.Elements(S+"comment").ToDictionary(n => (string)n.Attribute("ref"), StringComparer.OrdinalIgnoreCase);
        var shapes = NoteShapes(drawing).ToDictionary(p => p.address, p => p.shape, StringComparer.OrdinalIgnoreCase);
        var ids = drawing.Descendants(Vml+"shape").Select(s => (string)s.Attribute("id")).ToHashSet();
        var seen = new HashSet<string>();
        int number = 1024;
        foreach (var edit in edits) {
            if (edit.Row < 0 || edit.Row >= MaxRows || edit.Col < 0 || edit.Col >= MaxCols || edit.Text == null || edit.Text.Length > 32767)
                throw new Exception("Invalid comment or position.");
            string address = ColumnName(edit.Col + 1) + (edit.Row + 1).ToString(CultureInfo.InvariantCulture);
            if (!seen.Add(address)) throw new Exception("Invalid duplicate comment position.");
            known.TryGetValue(address, out var note);
            shapes.TryGetValue(address, out var shape);
            if (edit.Text == "") {
                note?.Remove();
                shape?.Remove();
                continue;
            }
            if (note == null) {
                int author = authors.Elements(S+"author").ToList().FindIndex(a => a.Value == "StatsDirect");
                if (author < 0) {
                    author = authors.Elements(S+"author").Count();
                    authors.Add(new XElement(S+"author", "StatsDirect"));
                }
                note = new XElement(S+"comment", new XAttribute("ref", address), new XAttribute("authorId", author));
                notes.Add(note);
            }
            if (NoteText(note) != edit.Text) {
                // Changing only visibility keeps all original rich text.
                var value = new XElement(S+"text", new XElement(S+"t", new XAttribute(XNamespace.Xml + "space","preserve"), Escape(edit.Text)));
                if (note.Element(S+"text") is XElement existing) existing.ReplaceWith(value);
                else note.AddFirst(value);
            }
            if (shape == null) {
                string id;
                do { id = "_x0000_s" + (++number); } while (!ids.Add(id));
                shape = AddNoteShape(drawing.Root, id, edit);
            }
            var style = ((string)shape.Attribute("style") ?? "").Split(';').Where(
                x => !string.IsNullOrWhiteSpace(x) && !x.TrimStart().StartsWith("visibility:", StringComparison.OrdinalIgnoreCase));
            shape.SetAttributeValue("style", string.Join(";", style.Append(edit.Visible ? "visibility:visible" : "visibility:hidden")));
            var data = shape.Element(VmlExcel+"ClientData");
            data.Elements(VmlExcel+"Visible").Remove();
            if (edit.Visible) data.Add(new XElement(VmlExcel+"Visible"));
        }
        return drawingId;
    }

    static readonly XNamespace Office = "urn:schemas-microsoft-com:office:office";
    static XElement AddNoteShape(XElement root, string id, CellNote edit) {
        if (!root.Elements(Vml+"shapetype").Any(t => (string)t.Attribute("id") == "_x0000_t202")) {
            root.Add(new XElement(Vml+"shapetype", new XAttribute("id", "_x0000_t202"), new XAttribute("coordsize","21600,21600"),
                new XAttribute(Office+"spt", 202), new XAttribute("path","m,l,21600r21600,l21600,xe"),
                new XElement(Vml+"stroke", new XAttribute("joinstyle","miter")),
                new XElement(Vml+"path", new XAttribute("gradientshapeok","t"), new XAttribute(Office+"connecttype","rect"))));
        }
        int left = Math.Min(edit.Col + 1, MaxCols - 4), top = Math.Min(edit.Row, MaxRows - 6);
        var data = new XElement(VmlExcel+"ClientData", new XAttribute("ObjectType","Note"),
            new XElement(VmlExcel+"MoveWithCells"), new XElement(VmlExcel+"SizeWithCells"),
            new XElement(VmlExcel+"Anchor", $"{left}, 10, {top}, 2, {left + 2}, 30, {top + 4}, 8"),
            new XElement(VmlExcel+"AutoFill","False"), new XElement(VmlExcel+"Row", edit.Row), new XElement(VmlExcel+"Column", edit.Col));
        var shape = new XElement(Vml+"shape", new XAttribute("id", id), new XAttribute("type", "#_x0000_t202"),
            new XAttribute("style", "position:absolute;width:144pt;height:78pt;z-index:1"), new XAttribute("fillcolor", "#ffffe1"),
            new XElement(Vml+"textbox", new XAttribute("style","mso-direction-alt:auto"), new XElement("div", new XAttribute("style","text-align:left"))), data);
        root.Add(shape);
        return shape;
    }
}
