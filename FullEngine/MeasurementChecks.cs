using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using StatsDirect.Builtins;
using StatsDirect.Templates;
using StatsDirect.UI;

// The local check behind AI Assist's distribution cards (Windows 5.4.8), exposed to the native pane as statsdirect_measurement_check.
// The Windows code is copied unchanged between windows-copy markers naming its lines in FullEngine/Upstream, and
// Tests/test_measurement_check.py checks that the copies still match: the Windows grid's diagnostics of two selected columns
// (frmSpreadsheetGear.MeasurementDiagnostics.cs) and the decision its pane draws as an interval card (IntervalDecision in
// ScriptAIPane.WorksheetAnalysis.cs), whose lines show the numbers in the user's culture, as on Windows. Only the reading is the
// Mac's: the grid reads the selection as an analysis of it would and sends the complete-pair differences or each column's values.
// Nothing computed here is sent to an AI provider. The numerics keep no shared state, so a check takes no engine lock and does not
// wait behind a running analysis.
public static class MeasurementChecks {
    const string Unrecognised = "The measurements to check are not in a recognised form.";
    // The branches of an interval card, in the order of its buttons.
    static readonly string[] Branches = { "large", "normal", "non-normal" };

    // Request: {design: "paired" | "independent", culture, separateSamples, read}. read is null when the grid could not read the
    // selection, {snapshot: path, pairs: n} or {differences: [...]} for paired measurements, and {samples: [{count, values}, {count,
    // values}]} for independent ones, with each column's values only when it has at most 100. separateSamples is the user's
    // confirmation that independent columns of the same size are two samples and not pairs; columns of different sizes need none.
    // Reply: the card as Windows' Display gives it for the decision, with what the pane needs for the branch buttons and the
    // unrounded values; or {error}.
    public static string Execute(string input) {
        try {
            using var document = JsonDocument.Parse(input);
            var request = document.RootElement;
            string design = request.ValueKind == JsonValueKind.Object && request.TryGetProperty("design", out var given)
                && given.ValueKind == JsonValueKind.String ? given.GetString() : null;
            if (design is not ("paired" or "independent")) throw new ArgumentException("Set design to paired or independent.");
            var previous = CultureInfo.CurrentCulture;
            try {
                CultureInfo.CurrentCulture = Culture(request);
                // The decision as Windows' ReadSelection leaves it (ScriptAIPane.WorksheetAnalysis.cs:174-181), from what the grid read;
                // unread when the grid could not read the selection.
                var decision = new IntervalDecision(design == "paired");
                if (request.TryGetProperty("read", out var read) && read.ValueKind != JsonValueKind.Null) {
                    if (decision.Paired) decision = decision with { Pairs = MeasurementDiagnostics.CheckPairedDifferences(Differences(read)) };
                    else {
                        // Two columns of different sizes are the two samples; columns of the same size wait for the user's
                        // answer to the pairing question, which the request carries as separateSamples (:177-180).
                        var columns = Samples(read);
                        bool confirmed = request.TryGetProperty("separateSamples", out var separate) && separate.ValueKind == JsonValueKind.True;
                        decision = decision with { Columns = columns, SeparateSamples = confirmed || columns.First.Count != columns.Second.Count };
                    }
                }
                // Display gives largeSample as the size the counts on the card imply (ShownLargeSample), the pairing question,
                // the verdict on normality and the plot advice.
                var card = new IntervalCard(decision.Kind, decision).Display();
                // For the branch buttons: the method and advice of each branch, and the feedback for a branch that contradicts the
                // counts shown (Windows refuses that branch, never non-normal: ApplyWorksheetAction, :716-720).
                card["methods"] = ByBranch(decision.Method);
                card["advice"] = ByBranch(decision.Advice);
                card["conflict"] = decision.ShownLargeSample is bool large ? decision.Conflict(large) : null;
                card["values"] = Values(decision);
                return card.ToJsonString();
            } finally { CultureInfo.CurrentCulture = previous; }
        } catch (Exception error) {
            return JsonSerializer.Serialize(new { error = error.Message });
        }
    }
    // The user's number format, scoped to the call as the calculator scopes it (CalculatorIO); without a name .NET knows, the invariant culture.
    static CultureInfo Culture(JsonElement request) {
        string name = request.TryGetProperty("culture", out var given) && given.ValueKind == JsonValueKind.String ? given.GetString() : "";
        try { return name.Length == 0 ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(name); }
        catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
    }
    // A paired read: the differences of the complete pairs, first column minus second in row order, from the snapshot file the grid
    // posted (one sheet with one column of numbers, as many as the pairs it counted; read as Excel saves read theirs) or inline.
    static List<double> Differences(JsonElement read) {
        if (read.ValueKind != JsonValueKind.Object) throw new ArgumentException(Unrecognised);
        if (read.TryGetProperty("snapshot", out var file) && file.ValueKind == JsonValueKind.String) {
            List<WorkbookIO.SheetData> sheets;
            using (var stream = File.OpenRead(file.GetString())) sheets = WorkbookIO.ReadSnapshot(stream);
            var column = sheets.Count == 1 && sheets[0].Columns.Count == 1 ? sheets[0].Columns.Values.Single() : null;
            if (column == null || Count(read, "pairs") != column.Nums.Count || column.Kinds.Any(kind => kind != 1)) throw new ArgumentException(Unrecognised);
            return column.Nums;
        }
        if (!read.TryGetProperty("differences", out var list) || list.ValueKind != JsonValueKind.Array) throw new ArgumentException(Unrecognised);
        var differences = new List<double>(list.GetArrayLength());
        foreach (var item in list.EnumerateArray())
            // A number beyond the range of a double is infinite here, which the Windows check refuses as too large.
            differences.Add(item.ValueKind != JsonValueKind.Number ? throw new ArgumentException(Unrecognised)
                : item.TryGetDouble(out double difference) ? difference : double.PositiveInfinity);
        return differences;
    }
    // An independent read: for each column, the count of its usable values and, when there are at most 100, the values.
    static IndependentSampleDiagnostics Samples(JsonElement read) {
        if (read.ValueKind != JsonValueKind.Object || !read.TryGetProperty("samples", out var samples) || samples.ValueKind != JsonValueKind.Array
            || samples.GetArrayLength() != 2) throw new ArgumentException(Unrecognised);
        var columns = samples.EnumerateArray().Select(Sample).ToArray();
        return new IndependentSampleDiagnostics(columns[0], columns[1]);
    }
    static MeasurementDistributionDiagnostics Sample(JsonElement sample) {
        int count = sample.ValueKind == JsonValueKind.Object ? Count(sample, "count") : -1;
        if (count < 0 || !sample.TryGetProperty("values", out var list) || list.ValueKind != JsonValueKind.Array
            || list.GetArrayLength() != (count <= MeasurementDistributionDiagnostics.LargeSampleThreshold ? count : 0)) throw new ArgumentException(Unrecognised);
        var values = new List<double>(list.GetArrayLength());
        foreach (var item in list.EnumerateArray())
            values.Add(item.ValueKind == JsonValueKind.Number && item.TryGetDouble(out double value) && !RunRecord.Missing(value) ? value
                : throw new ArgumentException(Unrecognised));
        return MeasurementDiagnostics.SummarizeSample(count, values);
    }
    static int Count(JsonElement element, string name) =>
        element.TryGetProperty(name, out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out int n) ? n : -1;
    // The diagnostics behind the card's lines, unrounded, for tests: null where Windows has none, and never a number JSON cannot hold.
    static JsonObject Values(IntervalDecision decision) =>
        decision.Pairs is { } pairs ? new JsonObject {
            ["count"] = pairs.Count, ["w"] = Finite(pairs.ShapiroWilkW), ["p"] = Finite(pairs.ShapiroWilkP),
            ["hasVariation"] = pairs.HasVariation, ["hasPotentialOutlier"] = pairs.HasPotentialOutlier, ["hasSkewSignal"] = pairs.HasSkewSignal,
            ["shape"] = pairs.Shape is { } shape ? new JsonObject {
                ["lowerQuartile"] = Finite(shape.LowerQuartile), ["upperQuartile"] = Finite(shape.UpperQuartile), ["skewness"] = Finite(shape.Skewness),
                ["excessKurtosis"] = Finite(shape.ExcessKurtosis), ["farOutCount"] = shape.FarOutCount, ["hasHeavyTails"] = shape.HasHeavyTails } : null }
        : decision.Columns is { } columns ? new JsonObject { ["first"] = Values(columns.First), ["second"] = Values(columns.Second) }
        : null;
    static JsonObject Values(MeasurementDistributionDiagnostics sample) =>
        new() { ["count"] = sample.Count, ["w"] = Finite(sample.ShapiroWilkW), ["p"] = Finite(sample.ShapiroWilkP) };
    // A JsonValue made directly from a double bypasses the serializer's number converter.
    static JsonNode Finite(double? value) => value is double x && double.IsFinite(x)
        ? JsonNode.Parse(StatsDirect.Formulas.RoundTripNumber.Text(x)) : null;
    static JsonObject ByBranch(Func<string, string> text) => new(Branches.Select(branch => KeyValuePair.Create(branch, (JsonNode)text(branch))));
    [UnmanagedCallersOnly]
    public static IntPtr Invoke(IntPtr input) => Marshal.StringToCoTaskMemUTF8(Execute(Marshal.PtrToStringUTF8(input) ?? "{}"));
    [UnmanagedCallersOnly]
    public static void Free(IntPtr result) => Marshal.FreeCoTaskMem(result);

    // Windows' WorksheetAction for an interval card, as far as its Display (ScriptAIPane.WorksheetAnalysis.cs:329-350) shows the
    // decision. The Mac pane keeps the token and feedback, computes canPlot from the count, and holds the plot itself.
    sealed record IntervalCard(string Kind, IntervalDecision Interval) {
        internal JsonObject Display() {
            var card = new JsonObject { ["kind"] = Kind };
            // windows-copy begin StatsDirectUI/UI/Learning/ScriptAIPane.WorksheetAnalysis.cs:356-361
            Interval?.AddDetails(card);
            if (Kind == "paired-interval" && Interval?.Pairs is { } pairs)
            {
                var (branch, reason) = IntervalDecision.SuggestPairedBranch(pairs);
                card["suggestedBranch"] = branch;
                card["recommendation"] = reason;
            // windows-copy end
            }
            return card;
        }
    }

    // The decision behind an interval card, as the Windows pane keeps it, without ReadSelection (:181-192), which reads the Windows
    // grid; Execute builds the decision from the request instead.
    // windows-copy begin StatsDirectUI/UI/Learning/ScriptAIPane.WorksheetAnalysis.cs:144-179
    private sealed record IntervalDecision(bool Paired, PairedDifferenceDiagnostics Pairs = null,
        IndependentSampleDiagnostics Columns = null, bool SeparateSamples = false)
    {
        /// <summary>
        /// What the card says when one of the two columns it has read may hold group labels, group codes or row numbers
        /// and not measurements. It stays on the card while nothing else is said there, and stops no choice.
        /// </summary>
        internal string LayoutCaution { get; init; }

        internal string Kind => Paired ? "paired-interval" : "independent-interval";

        internal bool ChecksAllowed { get; init; } = true;
        internal bool CanCheck => ChecksAllowed && (Paired ? Pairs == null : !SeparateSamples);

        internal bool? LargeSample => Pairs is { } pairs
            ? pairs.Count > MeasurementDistributionDiagnostics.LargeSampleThreshold
            : SeparateSamples ? ColumnsLarge : null;

        private bool? ColumnsLarge => Columns is { } columns
            ? Math.Min(columns.First.Count, columns.Second.Count) > MeasurementDistributionDiagnostics.LargeSampleThreshold
            : null;

        /// <summary>
        /// The size the counts on the card imply: the checked size, or, before the user confirms that the selected columns
        /// are the two samples, the size of those columns. A branch that contradicts counts the card shows is refused.
        /// </summary>
        internal bool? ShownLargeSample => LargeSample ?? ColumnsLarge;

        /// <summary>
        /// Two columns of the same size may be paired measurements on the same people or units. Before the user has confirmed
        /// them as separate samples, the independent card asks which they are, ahead of the distribution question.
        /// </summary>
        internal string PairingQuestion => !Paired && !SeparateSamples && Columns is { } columns
            && columns.First.Count == columns.Second.Count && columns.First.Count > 0
            ? $"Both columns hold {columns.First.Count} observation{(columns.First.Count == 1 ? "" : "s")}. Are you sure these are independent groups and not paired measurements on the same people or units?"
            : null;
        // windows-copy end

        // windows-copy begin StatsDirectUI/UI/Learning/ScriptAIPane.WorksheetAnalysis.cs:194-309
        internal string Method(string branch) => (Paired, branch) switch
        {
            (true, "non-normal") => "Wilcoxon",
            (true, _) => "TPaired",
            (false, "large") => "ZUnpaired",
            (false, "non-normal") => "MannWhitney",
            _ => "TUnpaired"
        };

        internal string Advice(string branch) => (Paired, branch) switch
        {
            (true, "large") => "The large-sample branch recommends the paired t test for the mean difference.",
            (true, "normal") => "The paired t test addresses the mean difference. This branch assumes approximately normal differences.",
            (true, "non-normal") => "The signed-rank test concerns a shift in location and assumes roughly symmetric differences. If the aim is specifically to estimate or test the mean difference, consider whether this answers your question.",
            (false, "large") => "The Help routes large, well-behaved samples to the two-sample Z test for the difference in means.",
            (false, "normal") => "The unpaired t test compares means. Consider the spread in each group before using an equal-variance result.",
            _ => "Mann–Whitney compares relative ordering between groups. Use that question to decide whether it fits your goal."
        };

        internal string Conflict(bool large) => Paired
            ? large
                ? "The local check found more than 100 complete pairs. Choose the large-sample route for the mean difference or the non-normal route for Wilcoxon signed ranks."
                : "The local check found at most 100 complete pairs. Choose the branch for the distribution of the differences."
            : large
                ? "The local check found more than 100 observations in each sample. Review their distributions before choosing a method."
                : "The local check found at most 100 observations in at least one sample. Choose the branch for the distributions within groups.";

        internal void AddDetails(JsonObject card)
        {
            card["sizeKnown"] = LargeSample.HasValue;
            card["canCheck"] = CanCheck;
            // The page offers only the branches that fit the counts shown, and asks about pairing first when that applies.
            card["largeSample"] = ShownLargeSample is bool shown ? JsonValue.Create(shown) : null;
            card["pairingQuestion"] = PairingQuestion;
            if (Pairs is { } pairs)
            {
                string summary = pairs.Count == 1 ? "Local check found 1 complete pair" : $"Local check found {pairs.Count} complete pairs";
                summary += NormalityText(pairs.ShapiroWilkW, pairs.ShapiroWilkP);
                if (pairs.ShapiroWilkW == null && LargeSample == false)
                    summary += ". " + pairs.ShapiroWilkUnavailable;
                var lines = new JsonArray(summary);
                if (LargeSample == true && pairs.Shape is { } shape)
                {
                    lines.Add($"Shape check · {shape.FarOutCount} beyond the 3× IQR fences");
                    if (shape.Skewness is double skewness && shape.ExcessKurtosis is double kurtosis)
                        lines.Add($"Skewness {skewness:G3} · Excess kurtosis {kurtosis:G3}");
                }
                card["diagnostics"] = lines;
                card["plotAdvice"] = "Also look at a plot of the differences.";
            }
            else if (Columns is { } columns)
            {
                var lines = new JsonArray();
                lines.Add($"Column 1: n = {columns.First.Count}" + NormalityText(columns.First.ShapiroWilkW, columns.First.ShapiroWilkP));
                lines.Add($"Column 2: n = {columns.Second.Count}" + NormalityText(columns.Second.ShapiroWilkW, columns.Second.ShapiroWilkP));
                card["diagnostics"] = lines;
                card["normality"] = NormalityInference(columns.First.ShapiroWilkP, columns.Second.ShapiroWilkP);
                card["plotAdvice"] = "Also look at plots of the data.";
            }
        }

        /// <summary>The verdict of the two Shapiro–Wilk results on normality within each group, in one short sentence; null without a result.</summary>
        internal static string NormalityInference(double? firstP, double? secondP)
        {
            const double level = 0.05;
            bool? first = firstP is double p1 ? p1 < level : null, second = secondP is double p2 ? p2 < level : null;
            return (first, second) switch
            {
                (null, null) => null,
                (true, true) => "Evidence against a normal distribution in both columns.",
                (true, false) => "Evidence against a normal distribution in column 1 only.",
                (false, true) => "Evidence against a normal distribution in column 2 only.",
                (false, false) => "No evidence against a normal distribution in either column.",
                (true, null) => "Evidence against a normal distribution in column 1. No result for column 2.",
                (false, null) => "No evidence against a normal distribution in column 1. No result for column 2.",
                (null, true) => "Evidence against a normal distribution in column 2. No result for column 1.",
                (null, false) => "No evidence against a normal distribution in column 2. No result for column 1."
            };
        }

        internal static (string Branch, string Reason) SuggestPairedBranch(PairedDifferenceDiagnostics pairs)
        {
            if (pairs.Count < 3)
                return (null, "Too few complete pairs to assess the distribution.");
            if (!pairs.HasVariation)
                return (null, "All the differences are the same, so there is no variation to test.");
            if (pairs.Count > MeasurementDistributionDiagnostics.LargeSampleThreshold)
            {
                var signals = new List<string>();
                if (pairs.HasPotentialOutlier) signals.Add("far-out differences");
                if (pairs.HasSkewSignal) signals.Add("pronounced skew");
                if (pairs.Shape?.HasHeavyTails == true) signals.Add("heavy tails");
                if (signals.Count == 0)
                    return ("large", "The shape checks found no substantial departure from a normal distribution.");

                // The verdict only. The Help page carries the guidance on choosing between the paired t test and signed ranks.
                return (null, "The shape checks flagged " + string.Join(", ", signals) + "." + (pairs.HasSkewSignal ? " " + SymmetryCondition : ""));
            }
            if (pairs.HasPotentialOutlier)
                return (null, "The box-plot check flagged an unusually distant difference.");
            if (pairs.HasSkewSignal)
                return (null, "The skewness check flagged an uneven shape. " + SymmetryCondition);
            if (pairs.ShapiroWilkP is not double p)
                return (null, "The normality check could not assess these differences.");
            if (p < 0.05)
                return ("non-normal", "Evidence against a normal distribution of the differences.");
            return ("normal", "No evidence against a normal distribution of the differences.");
        }

        /// <summary>The one condition kept beside a skew verdict: the non-normal choice leads to Wilcoxon signed ranks.</summary>
        private const string SymmetryCondition = "Wilcoxon signed ranks assumes roughly symmetric differences.";

        private static string NormalityText(double? w, double? p) => w.HasValue && p.HasValue
            ? $". Shapiro–Wilk W = {w.Value:G4}, P = {p.Value:G4}."
            : "";
    }
    // windows-copy end
}

namespace StatsDirect.UI {
    // windows-copy begin StatsDirectUI/UI/frmSpreadsheetGear.MeasurementDiagnostics.cs:11-36
    internal sealed record MeasurementDistributionDiagnostics(int Count, double? ShapiroWilkW, double? ShapiroWilkP)
    {
        internal const int LargeSampleThreshold = 100;
    }

    internal sealed record IndependentSampleDiagnostics(
        MeasurementDistributionDiagnostics First, MeasurementDistributionDiagnostics Second);

    internal sealed record PairedDifferenceDiagnostics(
        int Count, double? ShapiroWilkW, double? ShapiroWilkP,
        bool HasVariation, bool HasPotentialOutlier, bool HasSkewSignal, PairedDifferenceShape Shape = null)
    {
        /// <summary>
        /// Why a sample of at most 100 differences shows no Shapiro–Wilk result: too few differences or no variation, or,
        /// with at least three varying differences, a calculation that failed (their range can overflow, for example).
        /// </summary>
        internal string ShapiroWilkUnavailable => Count >= 3 && HasVariation
            ? "Shapiro–Wilk could not be calculated for these differences."
            : "Shapiro–Wilk needs at least three finite differences with some variation.";
    }

    internal sealed record PairedDifferenceShape(
        double LowerQuartile, double UpperQuartile, double? Skewness, double? ExcessKurtosis, int FarOutCount)
    {
        internal bool HasHeavyTails => ExcessKurtosis >= 2.0;
    }
    // windows-copy end

    // The Windows grid's checks of two selected columns (frmSpreadsheetGear.MeasurementDiagnostics.cs:40-61,103-113) on what the Mac grid
    // reads from them: it drops the rows without two values and subtracts (:52-53), and sends a column's usable values only (:109-110).
    internal static class MeasurementDiagnostics {
        // ReadPairedDifferences (:46-61), its row body from the difference on.
        internal static PairedDifferenceDiagnostics CheckPairedDifferences(IEnumerable<double> supplied) {
            var differences = new List<double>();
            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            foreach (double difference in supplied) {
                // windows-copy begin StatsDirectUI/UI/frmSpreadsheetGear.MeasurementDiagnostics.cs:54-58
                if (RunRecord.Missing(difference))
                    throw new InvalidOperationException("A paired difference is too large to check. Rescale the measurements and try again.");
                differences.Add(difference);
                min = Math.Min(min, difference);
                max = Math.Max(max, difference);
                // windows-copy end
            }
            return SummarizePaired(differences, min, max);
        }
        // CheckSelectedIndependentSamples (:103-113) for one column. The accumulator keeps the first 100 values, and Summarize gives a
        // column of more than 100 its count alone (:141-159), so the grid sends no values for such a column.
        internal static MeasurementDistributionDiagnostics SummarizeSample(int count, IReadOnlyList<double> values) {
            if (count > MeasurementDistributionDiagnostics.LargeSampleThreshold) return new MeasurementDistributionDiagnostics(count, null, null);
            var sample = new MeasurementAccumulator();
            foreach (double value in values) sample.Add(value);
            return sample.Summarize();
        }

        // windows-copy begin StatsDirectUI/UI/frmSpreadsheetGear.MeasurementDiagnostics.cs:274-363
        private sealed class MeasurementAccumulator
        {
            private readonly List<double> smallSample = new(MeasurementDistributionDiagnostics.LargeSampleThreshold);
            private int count;

            internal void Add(double value)
            {
                count++;
                if (count <= MeasurementDistributionDiagnostics.LargeSampleThreshold)
                    smallSample.Add(value);
            }

            internal MeasurementDistributionDiagnostics Summarize()
            {
                var normality = count <= MeasurementDistributionDiagnostics.LargeSampleThreshold
                    ? Parametric.ShapiroWilkDiagnostics(smallSample.ToArray()) : null;
                return new MeasurementDistributionDiagnostics(count, normality?.W, normality?.P);
            }
        }

        private static PairedDifferenceDiagnostics SummarizePaired(List<double> differences, double minimum, double maximum)
        {
            int count = differences.Count;
            bool hasVariation = maximum > minimum;
            if (!hasVariation)
                return new PairedDifferenceDiagnostics(count, null, null, false, false, false);

            bool large = count > MeasurementDistributionDiagnostics.LargeSampleThreshold;
            var sample = differences.ToArray();
            var normality = large ? null : Parametric.ShapiroWilkDiagnostics(sample);
            if (count < 4)
                return new PairedDifferenceDiagnostics(count, normality?.W, normality?.P, true, false, false);

            Array.Sort(sample);
            double lowerQuartile = InterpolatedQuartile(sample, 0.25);
            double upperQuartile = InterpolatedQuartile(sample, 0.75);
            double lower = lowerQuartile, upper = upperQuartile;

            // Rescale extreme data only for the comparisons and moments. Keep the reported quartiles in the original units.
            double span = maximum - minimum;
            if (double.IsInfinity(span))
            {
                double scale = Math.Max(Math.Abs(minimum), Math.Abs(maximum));
                for (int i = 0; i < sample.Length; i++) sample[i] /= scale;
                lower = InterpolatedQuartile(sample, 0.25);
                upper = InterpolatedQuartile(sample, 0.75);
            }
            else if (large && double.IsSubnormal(span))
            {
                for (int i = 0; i < sample.Length; i++) sample[i] = (sample[i] - minimum) / span;
                lower = InterpolatedQuartile(sample, 0.25);
                upper = InterpolatedQuartile(sample, 0.75);
            }
            double iqr = upper - lower;

            Parametric.normality_sk(sample, 0, count, out _, out _, out double skewness, out double kurtosis, out _, out _, out _, out _, out _, out _);
            bool skew = !RunRecord.Missing(skewness) && Math.Abs(skewness) >= 1.0;
            if (!large)
            {
                bool outlier = false;
                if (count >= PairedOutlierFence.MinimumPairs)
                {
                    double multiplier = PairedOutlierFence.Multiplier(count);
                    outlier = (lower - sample[0]) / multiplier > iqr || (sample[^1] - upper) / multiplier > iqr;
                }
                return new PairedDifferenceDiagnostics(count, normality?.W, normality?.P, true, outlier, skew);
            }

            int left = 0, right = count - 1;
            while (left <= right && (lower - sample[left]) / 3.0 > iqr) left++;
            while (right >= left && (sample[right] - upper) / 3.0 > iqr) right--;
            int farOut = left + (count - 1 - right);
            var shape = new PairedDifferenceShape(lowerQuartile, upperQuartile, RunRecord.Missing(skewness) ? null : skewness,
                RunRecord.Missing(kurtosis) ? null : kurtosis - 3.0, farOut);
            // Require at least 0.1% of pairs outside the outer fences so the warning does not depend on seeing just one point in a very large sample.
            return new PairedDifferenceDiagnostics(count, null, null, true, farOut * 1000L >= count, skew, shape);
        }

        private static double InterpolatedQuartile(double[] sorted, double fraction)
        {
            // Match the StatsDirect boxplot's conventional p(n + 1) quantile, using zero-based positions here.
            double position = Math.Clamp(fraction * (sorted.Length + 1) - 1.0, 0.0, sorted.Length - 1);
            int lower = (int)position;
            double remainder = position - lower;
            double first = sorted[lower];
            if (remainder == 0.0) return first;
            double next = sorted[lower + 1];
            double gap = next - first;
            return double.IsInfinity(gap) ? (1.0 - remainder) * first + remainder * next : first + remainder * gap;
        }
        // windows-copy end
    }
}
