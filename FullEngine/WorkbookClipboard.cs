using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

// Cells copied in Excel, as Excel holds them. The text of the copy has only what the worksheet shows: 3.14 for 3.14159, and 5-Jun for a
// date with its year. The same copy also has the cells themselves (com.microsoft.Embed-Source): an OLE compound file whose stream Package
// is a workbook that names the copied range in oleSize. It can be the whole workbook of the user, so only the copied range is read, and in
// memory: nothing else in it is returned, and nothing is written to a file or kept.
public static partial class WorkbookIO {
    // Rows and columns are counted from the first copied cell, without the blank cells. A value is a number, or text as the grid holds it for
    // a cell of its kind (KindNames). Format is the place of the cell's number format in Formats, and -1 for General. The rows and columns
    // that are hidden, first and last, are there because the text leaves out those that a filter hides.
    public sealed record CopiedColumn(int Column, List<int> Rows, List<int> Kinds, List<object> Values, List<int> Formats);
    public sealed record CopiedCells(int Rows, int Columns, List<int[]> HiddenRows, List<int[]> HiddenColumns, List<string> Formats, List<CopiedColumn> Cells);

    static CopiedCells ReadCopiedCells(byte[] copy) {
        using var zip = new ZipArchive(new MemoryStream(CopiedWorkbook(copy), false), ZipArchiveMode.Read);
        XElement book;
        using (var part = (Entry(zip, "xl/workbook.xml") ?? throw new Exception("The copied cells are not in a workbook.")).Open()) book = XDocument.Load(part).Root;
        var range = FormulaResultRegion((string)book.Element(S + "oleSize")?.Attribute("ref")) ?? throw new Exception("The copy does not say which cells it holds.");
        // The copied worksheet is the one in front, counted among sheets of every kind.
        int front = (int?)book.Element(S + "bookViews")?.Element(S + "workbookView")?.Attribute("activeTab") ?? 0;
        var name = (string)book.Element(S + "sheets")?.Elements(S + "sheet").ElementAtOrDefault(front)?.Attribute("name");
        var package = new Package(zip);
        var sheet = package.Sheets.Find(s => s.Name == name) ?? throw new Exception("The copied cells are not on a worksheet.");
        var data = new SheetData { Name = sheet.Name };
        int count = 0, formulas = 0, rows = 0, columns = 0;
        ReadSheet(zip, package, sheet, data, ref count, ref formulas, ref rows, ref columns, true, range);

        var formats = new List<string>();
        var places = new Dictionary<string, int> { [""] = -1 };
        var cells = new List<CopiedColumn>();
        foreach (var (column, source) in data.Columns) {
            // Every cell of a copied range has an entry in Extras: its number format (ReadSheet).
            var codes = source.Extras.ToDictionary(e => e.Key, e => e.Value);
            var copied = new CopiedColumn(column - range.FirstColumn, new(), new(), new(), new());
            for (int i = 0; i < source.Rows.Count; i++) {
                string code = codes.GetValueOrDefault(i, "");
                if (!places.TryGetValue(code, out int place)) { places[code] = place = formats.Count; formats.Add(code); }
                copied.Rows.Add(source.Rows[i] - range.FirstRow);
                copied.Kinds.Add(source.Kinds[i]);
                copied.Values.Add(source.Kinds[i] == 1 ? source.Nums[i] : source.TextAt(i));
                copied.Formats.Add(place);
            }
            cells.Add(copied);
        }
        List<int[]> Hidden(bool across, int first, int last) => data.HiddenSpans
            .Where(s => s.Columns == across && s.First <= last && s.Last >= first)
            .Select(s => new[] { Math.Max(s.First, first) - first, Math.Min(s.Last, last) - first }).ToList();
        return new CopiedCells(range.LastRow - range.FirstRow + 1, range.LastColumn - range.FirstColumn + 1,
            Hidden(false, range.FirstRow, range.LastRow), Hidden(true, range.FirstColumn, range.LastColumn), formats, cells);
    }

    static byte[] CopiedWorkbook(byte[] copy) {
        if (copy == null || copy.Length == 0) throw new Exception("There are no copied cells.");
        var file = new NPOI.POIFS.FileSystem.POIFSFileSystem(new MemoryStream(copy, false));
        if (!file.Root.HasEntry("Package")) throw new Exception("The copied cells are not in a workbook.");
        using var stream = file.CreateDocumentInputStream("Package");
        var workbook = new byte[stream.Length];
        int read = 0;
        while (read < workbook.Length) {
            int part = stream.Read(workbook, read, workbook.Length - read);
            if (part <= 0) throw new Exception("The copied cells are incomplete.");
            read += part;
        }
        return workbook;
    }
}
