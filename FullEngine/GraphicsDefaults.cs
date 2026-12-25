using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using StatsDirect.Charting;
using StatsDirect.Templates;
using StatsDirect.UI.Properties;

// Graphics > Options: what Windows offers there (ctlGraphicsOptions) and keeps in its preferences. The shared ChartPreferences reads and
// writes the ten series and the two fonts in Windows' own saved forms; the app keeps those between sessions and sends them with each run.
internal static class GraphicsDefaults {
    static readonly object gate = new();
    static readonly string[] shapes = { "Circle", "Square", "Triangle", "Plus", "Cross", "Circle with line", "Square with line", "Square with cross" };
    static readonly string[] lines = { "Solid", "Dashes", "Dots", "Dash and dot", "Dash and two dots" };
    static readonly string[] styles = { "Regular", "Bold", "Italic", "Bold italic" };
    // The fonts of the report's Format menu.
    static readonly string[] families = { "Arial", "Calibri", "Cambria", "Courier New", "Georgia", "Helvetica", "Menlo", "Times New Roman", "Trebuchet MS", "Verdana" };
    const string FirstTitleFont = "Arial;1;22pt", FirstLabelFont = "Arial;0;15pt";
    const double SmallestFont = 4, LargestFont = 96;
    // The options last taken from the app, so that a run which brings them again changes nothing and cannot disturb a chart being drawn.
    static (bool, string, string, string)? taken;
    static SDPreferences Shared => StatsDirect.UI.SdApplication.SoleInstance.Preferences;

    internal static Dictionary<string, object> Values() {
        lock (gate) {
            _ = ChartPreferences.MarkerTypes;   // they are read before they are written
            ChartPreferences.SaveFlags(); ChartPreferences.SaveFonts(); ChartPreferences.SaveMarkerTypes();
            return new() { ["useColour"] = Shared.ShouldUseColour, ["boxAxes"] = ChartPreferences.DefaultBoxAxes, ["markers"] = Settings.Default.Markers,
                ["titleFont"] = Settings.Default.TitleFont, ["labelFont"] = Settings.Default.LabelFont };
        }
    }
    /// <summary>Takes the options that the app saved, each by itself: one that cannot be used gives way to its default.</summary>
    internal static void Restore(JsonElement saved) {
        if (saved.ValueKind != JsonValueKind.Object) return;
        bool Flag(string name, bool otherwise) =>
            saved.TryGetProperty(name, out var value) && (value.ValueKind is JsonValueKind.True or JsonValueKind.False) ? value.GetBoolean() : otherwise;
        string Text(string name, string otherwise, Func<string, bool> usable) =>
            saved.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && usable(value.GetString()) ? value.GetString() : otherwise;
        static bool Font(string text) => FontDescriptor.TryParse(text, out var font) && font.SizeInPoints >= SmallestFont && font.SizeInPoints <= LargestFont;
        bool colour = Flag("useColour", true), box = Flag("boxAxes", false);
        string markers = Text("markers", "", text => ChartPreferences.TryParseMarkerTypes(text, out _));
        string title = Text("titleFont", FirstTitleFont, Font), label = Text("labelFont", FirstLabelFont, Font);
        lock (gate) {
            Shared.ShouldUseColour = colour;
            if (taken == (box, markers, title, label)) return;
            taken = (box, markers, title, label);
            Settings.Default.BoxAxes = box; Settings.Default.Markers = markers; Settings.Default.TitleFont = title; Settings.Default.LabelFont = label;
            ChartPreferences.InitSharedValues();
        }
    }
    static string Hex(ColorDescriptor colour) => $"#{colour.R:x2}{colour.G:x2}{colour.B:x2}";

    internal static void Ask(OperationJob job) {
        var fields = new List<Dictionary<string, object>>();
        void Add(string name, string label, object value, string kind, string group = null, object[] choices = null, double? min = null, double? max = null) =>
            fields.Add(new() { ["name"] = name, ["label"] = label, ["defaultValue"] = value, ["kind"] = kind, ["group"] = group, ["options"] = choices, ["min"] = min, ["max"] = max });
        static object[] Listed(string[] names, int first) => names.Select((name, i) => (object)new { value = (i + first).ToString(CultureInfo.InvariantCulture), label = name }).ToArray();
        string[] Families(string used) => families.Where(MacText.Has).Append(used).Distinct().OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
        void AddFont(string name, string group, FontDescriptor font) {
            string family = string.IsNullOrWhiteSpace(font.FontFamily) ? "Arial" : font.FontFamily;
            Add(name + "Family", "Font", family, "select", group, Families(family).Select(f => (object)new { value = f, label = f }).ToArray());
            Add(name + "Style", "Font style", (font.Style & 3).ToString(CultureInfo.InvariantCulture), "select", group, Listed(styles, 0));
            Add(name + "Size", "Size (points)", (double)font.SizeInPoints, "number", group, min: SmallestFont, max: LargestFont);
        }
        var series = Enumerable.Range(0, 10).Select(i => ChartPreferences.MarkerTypes[i].Clone()).ToArray();
        Add("noColour", "Do not use colour in graphs", !Shared.ShouldUseColour, "boolean");
        Add("boxAxes", "Box in all axes (top and right hand lines)", ChartPreferences.DefaultBoxAxes, "boolean");
        AddFont("title", "Title font", ChartPreferences.DefaultTitleFont);
        AddFont("label", "Axis label font", ChartPreferences.DefaultLabelFont);
        for (int i = 0; i < 10; i++) {
            string group = "Series " + (i + 1);
            Add("shape" + i, "Marker style", ((int)series[i].MarkerShape).ToString(CultureInfo.InvariantCulture), "select", group, Listed(shapes, 1));
            Add("colour" + i, "Marker colour", Hex(series[i].MarkerColor), "colour", group);
            Add("line" + i, "Line style", ((int)series[i].LineDashStyle).ToString(CultureInfo.InvariantCulture), "select", group, Listed(lines, 0));
            Add("width" + i, "Line thickness", ((int)series[i].Width).ToString(CultureInfo.InvariantCulture), "select", group, Listed(new[] { "1", "2", "3", "4" }, 1));
        }
        JsonElement? initial = null; string error = null;
        while (true) {
            var answer = job.Ask(new() { ["kind"] = "fields", ["name"] = "graphicsOptions", ["title"] = "Graphics options", ["prompt"] = "Graphics options for new charts",
                ["fields"] = fields, ["initial"] = initial, ["error"] = error, ["submitLabel"] = "Save options" });
            initial = answer.Clone();
            try {
                string Text(string name, string what) => answer.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString() : throw new ArgumentException("Choose " + what + ".");
                bool Flag(string name) => answer.TryGetProperty(name, out var value) && (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    ? value.GetBoolean() : throw new ArgumentException("Choose every graphics option.");
                int Listing(string name, string what, int lowest, int highest) =>
                    int.TryParse(Text(name, what), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= lowest && n <= highest ? n : throw new ArgumentException("Choose " + what + ".");
                FontDescriptor Font(string name, string what, FontDescriptor current) {
                    string family = Text(name + "Family", "the font of " + what);
                    if (!Families(current.FontFamily).Contains(family)) throw new ArgumentException("Choose a listed font for " + what + ".");
                    double size = answer.TryGetProperty(name + "Size", out var value) ? HostParameters.Number(value) : double.NaN;
                    if (!(size >= SmallestFont && size <= LargestFont)) throw new ArgumentException($"Enter a font size from {SmallestFont} to {LargestFont} points for {what}.");
                    return new FontDescriptor(family, Listing(name + "Style", "the font style of " + what, 0, 3), (float)size);
                }
                // Everything is checked before anything changes.
                bool colour = !Flag("noColour"), box = Flag("boxAxes");
                var title = Font("title", "the title", ChartPreferences.DefaultTitleFont); var label = Font("label", "the axis labels", ChartPreferences.DefaultLabelFont);
                for (int i = 0; i < 10; i++) {
                    string which = " of series " + (i + 1), hex = Text("colour" + i, "the marker colour" + which);
                    if (hex.Length != 7 || hex[0] != '#' || !int.TryParse(hex.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb))
                        throw new ArgumentException("Choose the marker colour" + which + ".");
                    series[i].MarkerShape = (MarkerShape)Listing("shape" + i, "the marker style" + which, 1, shapes.Length);
                    series[i].MarkerColor = series[i].LineColor = ColorDescriptor.FromArgb(rgb >> 16, rgb >> 8 & 255, rgb & 255);
                    series[i].LineDashStyle = (DashStyleDescriptor)Listing("line" + i, "the line style" + which, 0, lines.Length - 1);
                    int width = Listing("width" + i, "the line thickness" + which, 1, 4);
                    if (width != (int)series[i].Width) series[i].Width = width;
                }
                lock (gate) {
                    Shared.ShouldUseColour = colour; ChartPreferences.DefaultBoxAxes = box;
                    for (int i = 0; i < 10; i++) ChartPreferences.MarkerTypes[i] = series[i];
                    // As on Windows, one font serves the axis labels, the axis titles, the legend and the labels.
                    ChartPreferences.DefaultAxisLabelFont = ChartPreferences.DefaultAxisTitleFont = ChartPreferences.DefaultLabelFont = ChartPreferences.DefaultLegendFont = label;
                    ChartPreferences.DefaultTitleFont = title; taken = null;
                }
                job.Record("Graphics options", answer); return;
            } catch (ArgumentException ex) { error = ex.Message; }
        }
    }
}
