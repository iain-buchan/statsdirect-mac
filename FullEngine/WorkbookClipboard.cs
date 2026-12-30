using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using ExcelDataReader;

// Cells copied in Excel, as Excel holds them. The text of the copy has only what the worksheet shows: 3.14 for 3.14159, and 5-Jun for a
// date with its year. The same copy also has the cells themselves (com.microsoft.Embed-Source): an OLE compound file with a workbook that
// names the copied range. It is the whole workbook of the user, in the format that the workbook has: .xlsx or .xlsm, Strict Open XML,
// .xlsb, or .xls. Only the copied range is read, and in memory: nothing else is returned, and nothing is written to a file or kept.
public static partial class WorkbookIO {
    // Rows and columns are counted from the first copied cell, without the blank cells. A value is a number, or text as the grid holds it for
    // a cell of its kind (KindNames). Format is the place of the cell's number format in Formats, and -1 for General. The hidden rows and
    // columns, first and last, are there because the text of the copy leaves them out. Numbers has the number beneath each date and time, in a
    // column that has any.
    public sealed record CopiedColumn(int Column, List<int> Rows, List<int> Kinds, List<object> Values, List<int> Formats, List<double?> Numbers);
    public sealed record CopiedCells(int Rows, int Columns, List<int[]> HiddenRows, List<int[]> HiddenColumns, List<string> Formats, List<CopiedColumn> Cells);

    static CopiedCells ReadCopiedCells(byte[] copy) {
        if (copy.Length == 0) throw new Exception("There are no copied cells.");
        var file = new NPOI.POIFS.FileSystem.POIFSFileSystem(new MemoryStream(copy, false));
        byte[] Part(string name) {
            if (!file.Root.HasEntry(name)) throw new Exception("The copied cells are not in a workbook.");
            using var stream = file.CreateDocumentInputStream(name);
            var part = new byte[stream.Length];
            for (int read = 0; read < part.Length;) {
                int next = stream.Read(part, read, part.Length - read);
                if (next <= 0) throw new Exception("The copied cells are incomplete.");
                read += next;
            }
            return part;
        }
        // An .xls is a compound file itself; the others are packages inside one.
        var book = file.Root.HasEntry("Workbook") ? null : Part("Package");
        using var zip = book == null ? null : new ZipArchive(new MemoryStream(book, false), ZipArchiveMode.Read);
        var (range, fronts, sheets, transitional) = zip == null ? XlsRange(Part("Workbook"))
            : Entry(zip, "xl/workbook.bin") is ZipArchiveEntry binary ? XlsbRange(binary)
            : XlsxRange(Entry(zip, "xl/workbook.xml") ?? throw new Exception("The copied cells are not in a workbook."));
        // The copied worksheet is the one in front, counted among sheets of every kind. A workbook with several windows can have several in front.
        if (range == null || fronts.Distinct().Count() > 1) throw new Exception("The copy does not say which cells it holds.");
        var data = new SheetData { Name = sheets.ElementAtOrDefault(fronts.FirstOrDefault()) };
        bool date1904;
        if (transitional) {
            var package = new Package(zip);
            date1904 = package.Date1904;
            int count = 0, formulas = 0, rows = 0, columns = 0;
            ReadSheet(zip, package, package.Sheets.Find(s => s.Name == data.Name) ?? throw new Exception("The copied cells are not on a worksheet."),
                data, ref count, ref formulas, ref rows, ref columns, true, range);
        } else {
            // The other formats have the reader that opens such files (WorkbookImport.cs).
            using var reader = ExcelReaderFactory.CreateReader(new MemoryStream(book ?? copy, false));
            int sheet = 0;
            for (; reader.Name != data.Name; sheet++) if (!reader.NextResult()) throw new Exception("The copied cells are not on a worksheet.");
            LegacyNumbers own = null;
            date1904 = ReaderDate1904(reader);
            ReadValues(reader, data, sheet, date1904, new(), () => own ??= LegacyNumbers.Read(new MemoryStream(book ?? copy, false), null), range);
        }

        var formats = new List<string>();
        var places = new Dictionary<string, int> { [""] = -1 };
        var cells = new List<CopiedColumn>();
        foreach (var (column, source) in data.Columns) {
            // The number format of a cell is its extra text (ReadSheet and ReadValues).
            var codes = source.Extras.ToDictionary(e => e.Key, e => e.Value);
            // The days of a workbook that counts from 1904 have other numbers in the worksheet: its dates go by their text.
            bool Serial(int i) => source.HasSerial(i) && !(date1904 && source.Kinds[i] == 3);
            var copied = new CopiedColumn(column - range.FirstColumn, new(), new(), new(), new(), Enumerable.Range(0, source.Rows.Count).Any(Serial) ? new() : null);
            for (int i = 0; i < source.Rows.Count; i++) {
                string code = codes.GetValueOrDefault(i, "");
                if (!places.TryGetValue(code, out int place)) { places[code] = place = formats.Count; formats.Add(code); }
                copied.Rows.Add(source.Rows[i] - range.FirstRow);
                copied.Kinds.Add(source.Kinds[i]);
                copied.Values.Add(source.Kinds[i] == 1 ? source.Nums[i] : source.TextAt(i));
                copied.Formats.Add(place);
                copied.Numbers?.Add(Serial(i) ? source.Nums[i] : null);
            }
            cells.Add(copied);
        }
        List<int[]> Hidden(bool across, int first, int last) => data.HiddenSpans
            .Where(s => s.Columns == across && s.First <= last && s.Last >= first)
            .Select(s => new[] { Math.Max(s.First, first) - first, Math.Min(s.Last, last) - first }).ToList();
        return new CopiedCells(range.LastRow - range.FirstRow + 1, range.LastColumn - range.FirstColumn + 1,
            Hidden(false, range.FirstRow, range.LastRow), Hidden(true, range.FirstColumn, range.LastColumn), formats, cells);
    }

    // The copied range, the sheet in front in each window, and the names of the sheets, as each format holds them.
    static (FormulaRegion, List<int>, List<string>, bool) XlsxRange(ZipArchiveEntry part) {
        XElement book;
        using (var stream = part.Open()) book = XDocument.Load(stream).Root;
        var main = book.Name.Namespace;   // not the usual one in a Strict workbook
        return (FormulaResultRegion((string)book.Element(main + "oleSize")?.Attribute("ref")),
            book.Element(main + "bookViews")?.Elements(main + "workbookView").Select(v => (int?)v.Attribute("activeTab") ?? 0).ToList() ?? new(),
            book.Element(main + "sheets")?.Elements(main + "sheet").Select(s => (string)s.Attribute("name")).ToList() ?? new(), main == S);
    }
    static (FormulaRegion, List<int>, List<string>, bool) XlsbRange(ZipArchiveEntry part) {
        const int BrtOleSize = 0x225, BrtBookView = 0x9E, BrtBundleSh = 0x9C;
        FormulaRegion range = null; var fronts = new List<int>(); var sheets = new List<string>();
        using var stream = part.Open();
        foreach (var (type, data, _) in LegacyNumbers.Records(stream)) {
            int Number(int place) => BitConverter.ToInt32(data, place * 4);
            if (type == BrtOleSize) range = new FormulaRegion(Number(0), Number(1), Number(2), Number(3));
            else if (type == BrtBookView) fronts.Add(Number(6));
            else if (type == BrtBundleSh) { int at = 8; LegacyNumbers.WideString(data, ref at); sheets.Add(LegacyNumbers.WideString(data, ref at)); }
        }
        return (range, fronts, sheets, false);
    }
    static (FormulaRegion, List<int>, List<string>, bool) XlsRange(byte[] book) {
        const int OleSize = 0xDE, Window1 = 0x3D, BoundSheet = 0x85, Eof = 0x0A;
        FormulaRegion range = null; var fronts = new List<int>(); var sheets = new List<string>();
        int Number(int at) => BitConverter.ToUInt16(book, at);
        // The records before the first end of file belong to the workbook, and the rest to its sheets.
        for (int at = 4; Number(at - 4) != Eof; at += Number(at - 2) + 4) switch (Number(at - 4)) {
            case OleSize: range = new FormulaRegion(Number(at + 2), Number(at + 4), book[at + 6], book[at + 7]); break;
            case Window1: fronts.Add(Number(at + 10)); break;
            case BoundSheet: sheets.Add(((book[at + 7] & 1) != 0 ? Encoding.Unicode : Encoding.Latin1).GetString(book, at + 8, book[at + 6] * ((book[at + 7] & 1) + 1))); break;
        }
        return (range, fronts, sheets, false);
    }
}
