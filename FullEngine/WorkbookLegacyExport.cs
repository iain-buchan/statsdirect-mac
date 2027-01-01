using System;
using System.IO;
using System.Linq;
using System.Globalization;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;

public static partial class WorkbookIO {
    // Explicit data export: original package/formats/macros stay in the source.
    // Excel 97-2003 dimensions and string limits are checked before writing.
    static object ExportXls(Request request) {
        if (!string.IsNullOrEmpty(request.Id) && dataCopies.TryGetValue(request.Id, out var source) &&
            string.Equals(Path.GetFullPath(request.Path), source, StringComparison.OrdinalIgnoreCase))
            throw new Exception("Choose a new filename to keep the original workbook intact.");
        // What the copy may replace is settled as its name is accepted, as Save does (WorkbookIO.cs, ChosenName).
        var chosen = ChosenName.For(request);
        TestPause("accepted");
        System.Collections.Generic.List<SheetData> sheets;
        if (request.Snapshot != null) { using var stream = File.OpenRead(request.Snapshot); sheets = ReadSnapshot(stream); }
        else sheets = (request.Sheets ?? new()).Select(p => FromCells(p.Name, p.Cells ?? new())).ToList();
        if (sheets.Count == 0) throw new Exception("There are no worksheets to export.");
        CheckTabNames(sheets.Select(s => s.Name));
        using var book = new HSSFWorkbook();
        var date = book.CreateCellStyle(); date.DataFormat = book.CreateDataFormat().GetFormat("yyyy-mm-dd hh:mm:ss");
        var duration = book.CreateCellStyle(); duration.DataFormat = book.CreateDataFormat().GetFormat("[h]:mm:ss");
        foreach (var sheet in sheets) {
            var target = book.CreateSheet(sheet.Name); target.DefaultColumnWidth = 20;
            foreach (var col in sheet.Columns.Values) for (int i = 0; i < col.Rows.Count; i++) {
                var row = col.Rows[i];
                if (col.Col < 0 || col.Col >= 256 || row < 0 || row >= 65536)
                    throw new Exception("Excel 97-2003 (.xls) supports 65,536 rows and 256 columns. Export this workbook as .xlsx instead; no data was truncated.");
                var text = col.TextAt(i);
                if (text.Length > 32767) throw new Exception("A cell exceeds the Excel 97-2003 text limit (32,767 characters). No data was truncated.");
                var cell = (target.GetRow(row) ?? target.CreateRow(row)).CreateCell(col.Col);
                switch (col.Kinds[i]) {
                    case 0: cell.SetCellType(CellType.Blank); break;
                    case 1: cell.SetCellValue(col.Nums[i]); break;
                    case 3 or 4 when col.HasSerial(i): cell.SetCellValue(col.Nums[i]); cell.CellStyle = col.Kinds[i] == 3 ? date : duration; break;
                    // The loader's own readers: 1900-02-29 (serial 60) and R's UTC date-times keep their serials, a date
                    // before 1899-12-31 (which has none) is exported as its text, and a duration such as 26:00:00 is 26
                    // hours, not 26 days.
                    case 3 when TryDateSerial(text, false, out var serial): cell.SetCellValue(serial); cell.CellStyle = date; break;
                    case 4 when TryDuration(text, out var span) && !DurationBeyondLastDay(span.TotalDays, false): cell.SetCellValue(span.TotalDays); cell.CellStyle = duration; break;
                    case 5 when bool.TryParse(text, out var flag): cell.SetCellValue(flag); break;
                    default: cell.SetCellValue(text); break; // '=' remains literal text, never executable formulae.
                }
            }
        }
        // Written behind an owner-only staging folder and put in place as a saved workbook is (reliability audit R5, Codex 12:18
        // UTC): a replaced file keeps its mode, access list and group, a new file gets what its folder passes on, and a copy of an
        // opened workbook is no more open than the workbook (InstallWorkbook).
        var destination = Path.GetFullPath(request.Path);
        var parent = Path.GetDirectoryName(destination);
        if (!Directory.Exists(parent)) throw new DirectoryNotFoundException("The export destination folder was not found.");
        var staging = Path.Combine(parent, ".statsdirect-save-" + Guid.NewGuid().ToString("N"));
        var temporary = Path.Combine(staging, "workbook.xls");
        string opened = !string.IsNullOrEmpty(request.Id) && originals.TryGetValue(request.Id, out var original) && File.Exists(original.path) ? original.path : null;
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(staging);
        else Directory.CreateDirectory(staging, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try {
            if (OperatingSystem.IsMacOS()) CheckStaging(staging, destination, opened);
            using (var output = File.Create(temporary)) book.Write(output, true);
            if (OperatingSystem.IsMacOS()) InstallWorkbook(temporary, opened, destination, chosen);
            else {
                if (!OperatingSystem.IsWindows()) SetSavedWorkbookPermissions(temporary, opened, destination);
                File.Move(temporary, destination, true);
            }
        } finally {
            try { Directory.Delete(staging, recursive: true); } catch (Exception) when (Directory.Exists(staging)) { }
        }
        return new { ok = true, sheets = sheets.Count, dataCopy = true };
    }
}
