using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

public static partial class WorkbookIO {
    public sealed record Freeze(int Col, int Row);
    public sealed record ColumnWidth(int Col, double Width);
    public sealed record ViewSettings(string FontName = null, double? FontSize = null, bool? GridLines = null, bool? Headings = null);
    public sealed record CellNote(int Col, int Row, string Text, bool Visible);
    public sealed record CellStyle(int Col, int Row,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Bold = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Italic = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Underline = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string FontName = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? FontSize = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string FontColor = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string FillColor = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string NumberFormat = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string Alignment = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Reset = null);

    // Formatting stays on disk regardless of the display budget. Never allocate
    // a per-cell JSON object for millions of repeated number formats.
    const int DisplayStyleLimit = 32768;
    // The number formats of the cells whose look the page is not given with one: those past this limit, and those in Excel's own East
    // Asian formats, which have no code (a code of the same class stands for them). Only formats of dates, times and percentages are
    // here, so that a formula's new result is read as it will be when the workbook is opened again. Cells: column, first row, last
    // row and code of each run down a column.
    public sealed class FormatRuns {
        readonly Dictionary<string, int> known = new(StringComparer.Ordinal);
        readonly Dictionary<int, int> latest = new();
        public List<string> Codes { get; } = new();
        public List<int> Cells { get; } = new();
        internal void Add(int col, int row, string code) {
            if (!known.TryGetValue(code, out int index)) { known.Add(code, index = Codes.Count); Codes.Add(code); }
            if (latest.TryGetValue(col, out int at) && Cells[at + 2] == row - 1 && Cells[at + 3] == index) { Cells[at + 2] = row; return; }
            latest[col] = Cells.Count;
            Cells.Add(col); Cells.Add(row); Cells.Add(row); Cells.Add(index);
        }
    }
    static bool On(XElement font, string key) => font?.Element(S + key) is XElement flag &&
        (string)flag.Attribute("val") is not ("0" or "false" or "off" or "none");
    static string ColorText(XElement color) {
        string code = (string)color?.Attribute("rgb");
        return code != null && Regex.IsMatch(code, @"\A(?:[a-fA-F0-9]{2})?[a-fA-F0-9]{6}\z") ? "#" + code[^6..].ToUpperInvariant() : null;
    }
    // Excel's own number formats, which a workbook names by number alone. 14 and 22 are the short date, and the date and time, of the
    // region in which the workbook is opened.
    static readonly Dictionary<int, string> BuiltInCodes = new() {
        [1] = "0", [2] = "0.00", [3] = "#,##0", [4] = "#,##0.00", [9] = "0%", [10] = "0.00%", [11] = "0.00E+00", [12] = "# ?/?", [13] = "# ??/??",
        [14] = "mm-dd-yy", [15] = "d-mmm-yy", [16] = "d-mmm", [17] = "mmm-yy", [18] = "h:mm AM/PM", [19] = "h:mm:ss AM/PM", [20] = "h:mm", [21] = "h:mm:ss",
        [22] = "m/d/yy h:mm", [45] = "mm:ss", [46] = "[h]:mm:ss", [47] = "mm:ss.0", [48] = "##0.0E+0", [49] = "@"
    };
    static CellStyle DisplayStyle(XElement xf, List<XElement> fonts, List<XElement> fills, string code) {
        int fontId = (int?)xf.Attribute("fontId") ?? 0;
        int fillId = (int?)xf.Attribute("fillId") ?? 0;
        var font = fonts.ElementAtOrDefault(fontId);
        var fill = fills.ElementAtOrDefault(fillId)?.Element(S + "patternFill");
        string format = code ?? BuiltInCodes.GetValueOrDefault((int?)xf.Attribute("numFmtId") ?? 0);
        var result = new CellStyle(0, 0, On(font, "b") ? true : null, On(font, "i") ? true : null, On(font, "u") ? true : null,
            fontId != 0 ? (string)font?.Element(S + "name")?.Attribute("val") : null,
            fontId != 0 ? (double?)font?.Element(S + "sz")?.Attribute("val") : null, ColorText(font?.Element(S + "color")),
            (string)fill?.Attribute("patternType") == "solid" ? ColorText(fill.Element(S + "fgColor")) : null,
            format, (string)xf.Element(S + "alignment")?.Attribute("horizontal"));
        return result == new CellStyle(0, 0) ? null : result;
    }

    static void ChangeView(XElement views, WorksheetEdit edit) {
        var view = views.Element(S + "sheetView");
        if (view == null) {
            view = new XElement(S + "sheetView", new XAttribute("workbookViewId", 0));
            views.AddFirst(view);
        }
        if (edit.Settings?.GridLines is bool gridLines) view.SetAttributeValue("showGridLines", gridLines ? 1 : 0);
        if (edit.Settings?.Headings is bool headings) view.SetAttributeValue("showRowColHeaders", headings ? 1 : 0);
        if (edit.Freeze is not Freeze freeze) return;
        if (freeze.Row < 0 || freeze.Row >= MaxRows || freeze.Col < 0 || freeze.Col >= MaxCols) throw new Exception("Invalid freeze position.");
        view.Elements(S + "pane").Remove();
        view.Elements(S + "selection").Remove();
        view.Attribute("topLeftCell")?.Remove();
        if (freeze.Row == 0 && freeze.Col == 0) return;
        var topLeft = ColumnName(freeze.Col + 1) + (freeze.Row + 1).ToString(CultureInfo.InvariantCulture);
        string active = freeze.Row == 0 ? "topRight" : freeze.Col == 0 ? "bottomLeft" : "bottomRight";
        var pane = new XElement(S + "pane", new XAttribute("state", "frozen"),
            new XAttribute("topLeftCell", topLeft), new XAttribute("activePane", active));
        if (freeze.Col > 0) pane.SetAttributeValue("xSplit", freeze.Col);
        if (freeze.Row > 0) pane.SetAttributeValue("ySplit", freeze.Row);
        view.AddFirst(pane, new XElement(S + "selection", new XAttribute("pane", active), new XAttribute("activeCell", topLeft), new XAttribute("sqref", topLeft)));
    }

    // New formats clone the original cell's xf and font; a change to one
    // property must not replace its borders, protection, alignment or value.
    sealed class StyleWriter {
        readonly XElement fonts, fills, formats, styles;
        readonly Dictionary<(int original, CellStyle style), int> cache = new();
        readonly Dictionary<string, int> fontIds = new(), fillIds = new();
        public StyleWriter(XDocument doc, List<WorksheetEdit> edits) {
            CompleteStyles(doc.Root);
            fonts = doc.Root.Element(S + "fonts"); fills = doc.Root.Element(S + "fills"); styles = doc.Root.Element(S + "cellXfs");
            formats = doc.Root.Element(S + "numFmts");
            if (formats == null) {
                formats = new XElement(S + "numFmts", new XAttribute("count", 0));
                fonts.AddBeforeSelf(formats);
            }
            var normal = fonts.Element(S + "font");
            if (normal == null) throw new Exception("The workbook has no default font.");
            foreach (var edit in edits) if (edit.Settings is ViewSettings settings)
                ChangeFont(normal, new CellStyle(0, 0, FontName: settings.FontName, FontSize: settings.FontSize));
        }
        static string Rgb(string code) {
            if (!Regex.IsMatch(code, @"\A#[a-fA-F0-9]{6}\z")) throw new Exception("Invalid worksheet colour.");
            return "FF" + code[1..].ToUpperInvariant();
        }
        static void ChangeFont(XElement font, CellStyle style) {
            void Flag(string name, bool? value) {
                if (value == null) return;
                font.Elements(S + name).Remove();
                if (value == true) font.Add(new XElement(S + name));
            }
            Flag("b", style.Bold); Flag("i", style.Italic); Flag("u", style.Underline);
            if (!string.IsNullOrEmpty(style.FontName)) {
                if (style.FontName.Length > 63 || style.FontName.Any(char.IsControl)) throw new Exception("Invalid font name.");
                font.Elements(S + "name").Remove();
                font.Elements(S + "scheme").Remove();
                font.AddFirst(new XElement(S + "name", new XAttribute("val", style.FontName)));
            }
            if (style.FontSize is double size) {
                if (!(size >= 1 && size <= 409)) throw new Exception("Invalid font size.");
                font.Elements(S + "sz").Remove();
                font.Add(new XElement(S + "sz", new XAttribute("val", size)));
            }
            if (style.FontColor != null) {
                font.Elements(S + "color").Remove();
                if (style.FontColor != "") font.Add(new XElement(S + "color", new XAttribute("rgb", Rgb(style.FontColor))));
            }
        }
        static int Append(XElement parent, XElement child, Dictionary<string,int> ids = null) {
            string key = ids != null ? child.ToString(SaveOptions.DisableFormatting) : null;
            if (ids != null && ids.TryGetValue(key, out int existing)) return existing;
            int id = (int?)parent.Attribute("count") ?? parent.Elements().Count();
            if (id >= 65490) throw new Exception("This workbook already contains too many distinct cell formats.");
            parent.Add(child);
            parent.SetAttributeValue("count", id + 1);
            ids?.Add(key, id);
            return id;
        }
        int NumberFormat(string code) {
            if (code is "" or "General") return 0;
            if (code.Length > 255 || code.Any(char.IsControl)) throw new Exception("Invalid number format.");
            int own = BuiltInCodes.FirstOrDefault(f => f.Value == code).Key;
            if (own != 0) return own;
            var items = formats.Elements(S + "numFmt");
            var known = items.FirstOrDefault(n => (string)n.Attribute("formatCode") == code);
            if (known != null) return (int)known.Attribute("numFmtId");
            int id = Math.Max(163, items.Select(n => (int)n.Attribute("numFmtId")).DefaultIfEmpty().Max()) + 1;
            if (id >= 65536) throw new Exception("The workbook has too many number formats.");
            Append(formats, new XElement(S + "numFmt", new XAttribute("numFmtId", id), new XAttribute("formatCode", code)));
            return id;
        }
        public void Apply(XElement cell, CellStyle style) {
            int original = (int?)cell.Attribute("s") ?? 0;
            var key = (original, style with { Col = 0, Row = 0 });
            if (!cache.TryGetValue(key, out int id)) {
                var xf = new XElement(styles.Elements(S + "xf").ElementAt(original));
                // Paste Special replaces the supported format as a unit. A
                // plain source has no fields. Keep non-grid details such as
                // borders, wrapping and protection on the destination cell.
                if (style.Reset == true) {
                    foreach (var prefix in new[] { "font", "fill", "numFmt" })
                        xf.SetAttributeValue(prefix + "Id", 0);
                    foreach (var name in new[] { "applyFont", "applyFill", "applyNumberFormat" })
                        xf.SetAttributeValue(name, 1);
                    xf.Element(S + "alignment")?.Attribute("horizontal")?.Remove();
                }
                if (style.Bold != null || style.Italic != null || style.Underline != null || style.FontName != null || style.FontSize != null || style.FontColor != null) {
                    var font = new XElement(fonts.Elements(S + "font").ElementAt((int?)xf.Attribute("fontId") ?? 0));
                    ChangeFont(font, style);
                    xf.SetAttributeValue("fontId", Append(fonts, font, fontIds));
                    xf.SetAttributeValue("applyFont", 1);
                }
                if (style.FillColor != null) {
                    int index = 0;
                    if (style.FillColor != "") {
                        var pattern = new XElement(S + "patternFill", new XAttribute("patternType", "solid"),
                            new XElement(S + "fgColor", new XAttribute("rgb", Rgb(style.FillColor))),
                            new XElement(S + "bgColor", new XAttribute("indexed", 64)));
                        index = Append(fills, new XElement(S + "fill", pattern), fillIds);
                    }
                    xf.SetAttributeValue("fillId", index);
                    xf.SetAttributeValue("applyFill", 1);
                }
                if (style.NumberFormat != null) {
                    xf.SetAttributeValue("numFmtId", NumberFormat(style.NumberFormat));
                    xf.SetAttributeValue("applyNumberFormat", 1);
                }
                if (style.Alignment != null) {
                    if (style.Alignment is not ("left" or "center" or "right" or "general")) throw new Exception("Invalid cell alignment.");
                    var alignment = xf.Element(S + "alignment");
                    if (alignment == null) xf.AddFirst(alignment = new XElement(S + "alignment"));
                    alignment.SetAttributeValue("horizontal", style.Alignment);
                    xf.SetAttributeValue("applyAlignment", 1);
                }
                cache.Add(key, id = Append(styles, xf));
            }
            cell.SetAttributeValue("s", id);
        }
    }
}
