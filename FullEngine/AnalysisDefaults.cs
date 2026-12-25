using System;
using System.Collections.Generic;
using System.Text.Json;
using StatsDirect.Templates;

// The native host persists these six Analysis Options. Each running analysis
// holds its own snapshot, so changing defaults cannot change an open analysis.
internal static class AnalysisDefaults {
    internal static HeadlessPreferences Snapshot(SDPreferences p) => new() {
        CanDefaultConfidenceInterval=p.CanDefaultConfidenceInterval, DefaultConfidenceInterval=p.DefaultConfidenceInterval,
        DisplayDecimalPlaces=p.DisplayDecimalPlaces, PDecimalPlaces=p.PDecimalPlaces,
        UseScientificNotationForSmallPValues=p.UseScientificNotationForSmallPValues, SelectGroupsByIdentifier=p.SelectGroupsByIdentifier,
        MetaCC=p.MetaCC, MetaExact=p.MetaExact, MetaPlotCI=p.MetaPlotCI, MetaPlotMethod=p.MetaPlotMethod,
        DelayContinuityCorrection=p.DelayContinuityCorrection, ShouldUseColour=p.ShouldUseColour
    };
    internal static Dictionary<string, object> Values(SDPreferences p) => new() {
        ["meta-exact"]=p.MetaExact, ["meta-delay"]=p.DelayContinuityCorrection, ["meta-cc"]=p.MetaCC,
        ["meta-plot-ci"]=p.MetaPlotCI, ["meta-plot-method"]=p.MetaPlotMethod,
        ["use-default-ci"]=p.CanDefaultConfidenceInterval,
        ["default-ci"]=(p.DefaultConfidenceInterval*100).ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["selectGroupsByIdentifier"]=p.SelectGroupsByIdentifier,
        ["decp"]=p.DisplayDecimalPlaces.ToString(), ["pdecp"]=p.PDecimalPlaces.ToString(),
        ["use-scientific-notation-for-small-p-values"]=p.UseScientificNotationForSmallPValues
    };
    // The options that the app saved, read as Windows reads its own preferences (Settings.Read): each keeps its default unless it holds a
    // value of its type that StatsDirect can use, so one that cannot be used costs only itself and never stops an analysis.
    internal static void Restore(SDPreferences target, JsonElement saved) {
        if (saved.ValueKind != JsonValueKind.Object) return;
        bool Flag(string name, bool otherwise) =>
            saved.TryGetProperty(name, out var value) && (value.ValueKind is JsonValueKind.True or JsonValueKind.False) ? value.GetBoolean() : otherwise;
        double? Number(string name, Func<double, bool> usable) {
            if (!saved.TryGetProperty(name, out var value)) return null;
            try { double n = HostParameters.Number(value); return usable(n) ? n : null; } catch (ArgumentException) { return null; }
        }
        double? Whole(string name, int lowest, int highest) => Number(name, n => n == Math.Truncate(n) && n >= lowest && n <= highest);
        target.CanDefaultConfidenceInterval = Flag("use-default-ci", target.CanDefaultConfidenceInterval);
        target.SelectGroupsByIdentifier = Flag("selectGroupsByIdentifier", target.SelectGroupsByIdentifier);
        target.UseScientificNotationForSmallPValues = Flag("use-scientific-notation-for-small-p-values", target.UseScientificNotationForSmallPValues);
        target.MetaExact = Flag("meta-exact", target.MetaExact);
        target.DelayContinuityCorrection = Flag("meta-delay", target.DelayContinuityCorrection);
        target.MetaPlotCI = Flag("meta-plot-ci", target.MetaPlotCI);
        if (Number("default-ci", n => n > 0 && n < 100) is double confidence) target.DefaultConfidenceInterval = confidence / 100;
        if (Number("meta-cc", n => n == -9 || n > 0 && n < 1) is double correction) target.MetaCC = correction;
        if (Whole("meta-plot-method", 1, 7) is double axis) target.MetaPlotMethod = (int)axis;
        if (Whole("decp", 2, 12) is double decimals) target.DisplayDecimalPlaces = (int)decimals;
        if (Whole("pdecp", 3, 7) is double pDecimals) target.PDecimalPlaces = (int)pDecimals;
    }
    // The options of a form: every one must be a listed choice.
    internal static void Apply(SDPreferences target, JsonElement options) {
        if (options.ValueKind == JsonValueKind.Undefined || options.ValueKind == JsonValueKind.Null) return;
        if (options.ValueKind != JsonValueKind.Object) throw new ArgumentException("Invalid saved analysis options.");
        // The layout switch can save just its own preference before Analysis Options has
        // ever been opened. Overlay saved keys on this analysis's existing defaults.
        bool useDefault=options.TryGetProperty("use-default-ci",out var useDefaultValue)?useDefaultValue.GetBoolean():target.CanDefaultConfidenceInterval;
        double confidence=options.TryGetProperty("default-ci",out var confidenceValue)?HostParameters.Number(confidenceValue):target.DefaultConfidenceInterval*100;
        int decimals=options.TryGetProperty("decp",out var decimalsValue)?(int)HostParameters.Number(decimalsValue):target.DisplayDecimalPlaces;
        int pDecimals=options.TryGetProperty("pdecp",out var pDecimalsValue)?(int)HostParameters.Number(pDecimalsValue):target.PDecimalPlaces;
        bool groups=options.TryGetProperty("selectGroupsByIdentifier",out var groupsValue)?groupsValue.GetBoolean():target.SelectGroupsByIdentifier;
        bool scientific=options.TryGetProperty("use-scientific-notation-for-small-p-values",out var scientificValue)?scientificValue.GetBoolean():target.UseScientificNotationForSmallPValues;
        if (confidence is not (80 or 85 or 90 or 95 or 99) || decimals<2 || decimals>12 || pDecimals<3 || pDecimals>7)
            throw new ArgumentException("Invalid analysis defaults. Choose a listed confidence level and decimal precision.");
        if(options.TryGetProperty("meta-cc",out var cc)) {
            double n=HostParameters.Number(cc); if(n != -9 && n != .5 && n != .01)throw new ArgumentException("Choose a listed continuity correction.");target.MetaCC=n;
        }
        if(options.TryGetProperty("meta-plot-method",out var method)) {
            double n=HostParameters.Number(method);if(n<1||n>7||n!=Math.Truncate(n))throw new ArgumentException("Choose a listed meta-analysis plot axis.");target.MetaPlotMethod=(int)n;
        }
        if(options.TryGetProperty("meta-exact",out var exact))target.MetaExact=exact.GetBoolean();
        if(options.TryGetProperty("meta-delay",out var delay))target.DelayContinuityCorrection=delay.GetBoolean();
        if(options.TryGetProperty("meta-plot-ci",out var ci))target.MetaPlotCI=ci.GetBoolean();
        target.CanDefaultConfidenceInterval=useDefault; target.DefaultConfidenceInterval=confidence/100;
        target.DisplayDecimalPlaces=decimals; target.PDecimalPlaces=pDecimals;
        target.SelectGroupsByIdentifier=groups; target.UseScientificNotationForSmallPValues=scientific;
    }
}
