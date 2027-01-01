using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using FormulaEntry = StatsDirect.Formulas.FormulaEntry;

public static partial class WorkbookIO {
    // The formula group in an open snapshot holds unprefixed expressions from <f>.
    // Saving one requires an explicit leading '=' on a blank, uncached edit. Never
    // infer a formula from cell text or re-author imported expressions by default.
    // What was typed is read here by the formula engine's own reader and made into the file's text, whatever the page
    // made of it: for one formula that Excel does not take, it calls the whole workbook damaged. (`opened` and
    // `definedNames`: the worksheets and the names of the workbook that is open, as its file has them; a new one has
    // neither. `edits` says what became of the worksheets.)
    static int ValidateFormulaEdits(List<SheetData> sheets, List<string> opened, List<WorksheetEdit> edits, List<CalculationName> definedNames) {
        if (!sheets.Any(s => s.Columns.Values.Any(c => c.Formulas.Count != 0))) return 0;
        var names = opened == null ? SheetNames(sheets) : edits == null ? opened : edits.Select(e => e.Name).ToList();
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count || opened == null && !names.SequenceEqual(sheets.Select(s => s.Name)))
            throw new InvalidDataException("Use valid, distinct worksheet names before saving formulas.");
        var entry = new FormulaEntry(opened ?? names, definedNames?.Select(n => (n.Name, n.Formula, n.Sheet)));
        if (opened != null && edits != null && !entry.Worksheets(edits.Select(e => (e.SourceName, e.Name)).ToList()))
            throw new InvalidDataException("Use valid, distinct worksheet names before saving formulas.");
        int count = 0;
        foreach (var sheet in sheets) foreach (var col in sheet.Columns.Values) {
            if (col.Formulas.Count == 0) continue;
            if (col.Rows.Distinct().Count() != col.Rows.Count)
                throw new InvalidDataException("Duplicate edit within a formula column.");
            col.FormulaEntry = entry;
            col.Authored = new();
            var textOrdinals = col.Texts.Select(t => t.Key).ToHashSet();
            foreach (var (i, value) in col.Formulas) {
                if (i < 0 || i >= col.Rows.Count || col.Authored.ContainsKey(i) || col.Kept?.Contains(i) == true || !value.StartsWith('='))
                    throw new InvalidDataException($"{sheet.Name}: a formula could not be saved. Undo the last change, then save.");
                // An array of the file whose formula stays as the file has it, because the calculation has stopped and the page
                // no longer knows how it reads, but whose range is given up: another edit takes a cell of it (StreamSheet).
                if (value == "=~K~") {
                    if (opened == null || col.Kinds[i] != 0 || !double.IsNaN(col.Nums[i]) || textOrdinals.Contains(i))
                        throw new InvalidDataException("An array formula of the file must be kept without a value.");
                    (col.Kept ??= new()).Add(i);
                    continue;
                }
                // These SCOL/JSON markers are never workbook formulas. After
                // clearing an anchor the user may have typed a literal there.
                // Only the clear can carry a value. Recheck ownership on save.
                if (value == "=~C~") {
                    if (col.Kinds[i] switch {
                        0 => !double.IsNaN(col.Nums[i]) || textOrdinals.Contains(i),
                        1 => !double.IsFinite(col.Nums[i]) || textOrdinals.Contains(i),
                        >= 2 and <= 6 => !double.IsNaN(col.Nums[i]) && !col.HasSerial(i) || !textOrdinals.Contains(i),
                        _ => true
                    }) throw new InvalidDataException("Invalid replacement for a cleared formula.");
                    col.Authored.Add(i, "");
                } else if (col.Kinds[i] != 0 || !double.IsNaN(col.Nums[i]) || textOrdinals.Contains(i))
                    throw new InvalidDataException("An edited formula must have no saved result.");
                else {
                    bool dynamic = value.StartsWith("=~D~", StringComparison.Ordinal);
                    string text = entry.ToFile(value[(dynamic ? 4 : 1)..], sheet.Name, dynamic) ?? throw new InvalidDataException(
                        $"{sheet.Name}!{ColumnName(col.Col + 1)}{col.Rows[i] + 1}: This formula cannot be saved. Use supported functions and local worksheet references.");
                    col.Authored.Add(i, PlainSpelling(text));
                    if (dynamic) (col.Dynamic ??= new()).Add(i);
                }
                count++;
            }
        }
        return count;
    }

    // An old calculation chain cannot describe new dependencies. Drop only a
    // declared, internal calculation-chain part and its two package references.
    static HashSet<string> RemoveFormulaChain(ZipArchive source, Dictionary<string, XDocument> replaced) {
        const string path = "xl/_rels/workbook.xml.rels";
        var relationships = ReadXml(source, path);
        var parts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rel in relationships.Root.Elements().Where(e => (string)e.Attribute("Type") == Rel.NamespaceName + "/calcChain").ToList()) {
            var target = ResolveTarget((string)rel.Attribute("Target"));
            if ((string)rel.Attribute("TargetMode") == "External" || ReadXml(source, target).Root.Name != S + "calcChain")
                throw new InvalidDataException("The workbook calculation chain is invalid.");
            parts.Add(target);
            rel.Remove();
        }
        if (parts.Count != 0) {
            replaced[path] = relationships;
            var types = ReadXml(source, "[Content_Types].xml");
            types.Root.Elements().Where(e => parts.Contains(((string)e.Attribute("PartName"))?.TrimStart('/'))).Remove();
            replaced["[Content_Types].xml"] = types;
        }
        return parts;
    }

    // Excel for Mac adds ca="1" to ordinary volatile formulas. It requests
    // recalculation and confers no ownership over other cells. Additional or
    // namespaced attributes still require the read-only path.
    static bool ScalarRecalcFlag(XmlReader reader) =>
        reader.NamespaceURI == MainNs && reader.AttributeCount == 1 && reader.GetAttribute("ca") == "1";

    // A vm index is normally opaque. A narrowly identifiable Excel for Mac
    // exception is the sole cached #NAME? rich error for unsupported functions.
    // Follow only the fixed internal relationships below, with unambiguous
    // type, block, structure and value indices. Never resolve user-defined URLs.
    static bool HasSingleNameError(ZipArchive zip, XElement relationships) {
        const string office = "http://schemas.microsoft.com/office/2017/06/relationships/";
        XNamespace rd = "http://schemas.microsoft.com/office/spreadsheetml/2017/richdata";
        XElement Part(string type, string target) {
            var links = relationships.Elements(PackageRel+"Relationship")
                .Where(e => (string)e.Attribute("Type") == type).Take(2).ToArray();
            if (links.Length != 1 || (string)links[0].Attribute("TargetMode") is not (null or "Internal") ||
                (string)links[0].Attribute("Target") != target) return null;
            var entries = zip.Entries.Where(e => string.Equals(e.FullName, "xl/"+target, StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray();
            const int limit = 16384;
            if (entries.Length != 1 || entries[0].Length > limit) return null;
            using var stream = entries[0].Open();
            using var xml = XmlReader.Create(stream, new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = limit });
            return XElement.Load(xml);
        }
        static bool Children(XElement element, params XName[] names) =>
            element != null && element.Elements().Select(e => e.Name).SequenceEqual(names);
        static bool One(XElement element) => (string)element?.Attribute("count") == "1";
        try {
            var metadata = Part(Rel.NamespaceName + "/sheetMetadata", "metadata.xml");
            if (metadata?.Name != S+"metadata" || !Children(metadata, S+"metadataTypes", S+"futureMetadata", S+"valueMetadata")) return false;
            var types = metadata.Element(S+"metadataTypes");
            var type = types.Element(S+"metadataType");
            var future = metadata.Element(S+"futureMetadata");
            var ext = future.Element(S+"bk")?.Element(S+"extLst")?.Element(S+"ext");
            var values = metadata.Element(S+"valueMetadata");
            var rc = values.Element(S+"bk")?.Element(S+"rc");
            if (!One(types) || !Children(types,S+"metadataType") || !Children(type) ||
                (string)type.Attribute("name") != "XLRICHVALUE" || type.Attribute("cellMeta") != null ||
                !One(future) || (string)future.Attribute("name") != "XLRICHVALUE" ||
                !Children(future,S+"bk") || !Children(future.Element(S+"bk"),S+"extLst") ||
                !Children(future.Element(S+"bk").Element(S+"extLst"),S+"ext") ||
                (string)ext.Attribute("uri") != "{3e2802c4-a4d2-4d8b-9148-e3be6c30e623}" ||
                !Children(ext,rd+"rvb") || (string)ext.Element(rd+"rvb").Attribute("i") != "0" ||
                !One(values) || !Children(values,S+"bk") || !Children(values.Element(S+"bk"),S+"rc") ||
                !Children(rc) || (string)rc.Attribute("t") != "1" || (string)rc.Attribute("v") != "0") return false;
            var structures = Part(office+"rdRichValueStructure","richData/rdrichvaluestructure.xml");
            var structure = structures?.Element(rd+"s");
            if (structures?.Name != rd+"rvStructures" || !One(structures) || !Children(structures,rd+"s") ||
                (string)structure.Attribute("t") != "_error" || !Children(structure,rd+"k",rd+"k") ||
                !structure.Elements().All(e => !e.HasElements && (string)e.Attribute("t") == "i") ||
                !structure.Elements().Select(e => (string)e.Attribute("n")).SequenceEqual(["errorType","subType"])) return false;
            var data = Part(office+"rdRichValue","richData/rdrichvalue.xml");
            var error = data?.Element(rd+"rv");
            return data?.Name == rd+"rvData" && One(data) && Children(data,rd+"rv") && (string)error.Attribute("s") == "0" &&
                Children(error,rd+"fb",rd+"v",rd+"v") && (string)error.Element(rd+"fb").Attribute("t") == "e" &&
                error.Elements().All(e => !e.HasElements) && error.Elements().Select(e => e.Value).SequenceEqual(["#NAME?","4","1"]);
        } catch (Exception ex) when (ex is XmlException or IOException or InvalidDataException) { return false; }
    }

    static bool MacNameErrorCell(XmlReader reader) =>
        reader.NamespaceURI == MainNs && reader.GetAttribute("vm") == "1" && reader.GetAttribute("t") == "e" &&
        reader.AttributeCount == 2 + (reader.GetAttribute("r") == null ? 0 : 1) + (reader.GetAttribute("s") == null ? 0 : 1);

    static bool MacNameErrorFormula(string formula) =>
        formula.StartsWith("_xlfn.ENCODEURL(", StringComparison.OrdinalIgnoreCase) ||
        formula.StartsWith("_xlfn.FILTERXML(", StringComparison.OrdinalIgnoreCase);
}
