using System;
using RoundTripNumber = StatsDirect.Formulas.RoundTripNumber;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.Utilities;

internal static class HostParameters {
    static object Choice(string value, string label, bool selected = false) => new { value, label, selected };
    // A report as the shared renderer writes it, which shows * for a missing figure (Windows 5.4.20).
    internal static string Report(IRenderable renderable, ITemplateHost host) => new StatsDirect.TemplateProcessing.HtmlRenderer(host).Render(renderable);
    // What a number may be. A limit that the operation does not set is not a figure to show.
    static string Limits(string number, double least, double most, bool atLeast, bool atMost) =>
        atLeast && atMost ? $"Enter {number} from {least} to {most}." : atLeast ? $"Enter {number} of {least} or more." : atMost ? $"Enter {number} of {most} or less." : $"Enter {number}.";
    static FilledParameter Previous(string name, ParameterBag context) => name != null && context.TryGetValue(name, out var value) && value?.IsInputParameter == true ? value : null;
    internal static Dictionary<string, object> Describe(Parameter p, ITemplateProcessor processor, ParameterBag context, SDPreferences preferences, bool? groupsByIdentifier = null) {
        // Windows reopens follow-on controls with their existing inputs. Generated
        // seeds and other force-default ranges explicitly opt out of this behaviour.
        var previous = p is RangeParameter { ForceDefault: true } ? null : Previous(p.Name, context);
        var d = new Dictionary<string, object> { ["name"] = p.Name, ["title"] = p.Title ?? p.Operation?.ToString() ?? "Analysis options", ["prompt"] = p.Prompt(processor, context, p.Title ?? "Enter a value"), ["rubric"] = p.Rubric(processor, context), ["skip"] = p.CancelSkipsParameter };
        switch (p) {
            case BooleanParameter b: d["kind"] = "boolean"; d["defaultValue"] = previous?.IsBoolean == true ? previous.AsBoolean : b.DefaultValue(processor, context) ?? false; break;
            case ConfidenceIntervalParameter c: d["kind"] = "confidence"; d["defaultValue"] = (previous?.IsDouble == true ? previous.AsDouble : c.DefaultValue(processor, context) ?? preferences.DefaultConfidenceInterval) * 100; break;
            case DoubleParameter n: d["kind"] = "number"; d["defaultValue"] = previous?.IsDouble == true ? previous.AsDouble : n.DefaultValue(processor, context); d["min"] = n.MinimumValue(processor, context); d["max"] = n.MaximumValue(processor, context); break;
            case IntegerParameter n: d["kind"] = "integer"; d["defaultValue"] = previous?.IsInt32 == true ? previous.AsInt32 : n.DefaultValue(processor, context); d["min"] = n.MinimumValue; d["max"] = n.MaximumValue; break;
            case StringParameter s: d["kind"] = "text"; d["defaultValue"] = previous?.IsString == true ? previous.AsString : s.DefaultValue(processor, context); d["maxLength"] = s.MaxLength; break;
            case DateParameter date: d["kind"] = "text"; d["date"] = true; d["defaultValue"] = DateEntry(previous?.AsObject is DateTime savedDate ? savedDate : date.HasDefaultValue ? date.DefaultValue(processor, context) : DateTime.Today); break;
            case OptionParameter o:
                var offered = o.Options.Where(x => x.AvailableIf(processor, context)).ToArray();
                d["kind"] = "option"; d["options"] = offered.Select(x => Choice(x.Value, x.Label)).ToArray();
                // As on Windows, a list that drops down opens at its first entry. A set of buttons with no default opens with none chosen, and the
                // person must choose: counts of events with or without their exposure are different analyses.
                d["defaultValue"] = previous?.IsString == true ? previous.AsString
                    : o.DefaultValue(processor, context) ?? (o.OptionFormatType == OptionFormatType.Dropdown ? offered.FirstOrDefault()?.Value : null);
                break;
            case OptionsParameter o: d["kind"] = "options"; d["options"] = o.Options.Select(x => Choice(x.Name, x.Label, Previous(x.Name,context)?.AsObject is bool selected ? selected : x.Selected)).ToArray(); break;
            case FrameParameter f:
                Grid(d, f.MinimumColumns(processor, context), f.MaximumColumns(processor, context));
                d["autoSelect"] = f.CanSelect && !f.ShouldClearSelectionFirst;
                d["clearSelection"] = f.ShouldClearSelectionFirst;
                d["mode"] = f.DataAcquisitionMode.ToString(); d["equalLength"] = f.ColumnsAreSameLength;
                if (!f.CanSelect) d["screen"] = true;
                if (SupportsWorksheetSlices(f)) d["supportsSlices"] = true;
                var matchedFrame = f.HasLength ? null : MatchedFrame(f, context);
                if (f.HasLength) d["length"] = f.Length(processor, context);
                else if (matchedFrame != null) d["length"] = matchedFrame.MaxRows;
                // The form proposes these physical bounds when they contain the requested number
                // of visible rows. CheckSelectedRows and CheckPredictorRows still compare every
                // physical row, including the gaps from a filter or hidden rows.
                if (matchedFrame != null && matchedFrame.MaxRows >= 1 && MatchedRows(matchedFrame) is { Length: > 0 } matchedRows)
                    d["matchedRows"] = new { first = matchedRows[0] + 1, last = matchedRows[^1] + 1 };
                // Windows lets these frames come from long data: one data column plus group identifiers
                // (or treatment and block identifiers), pivoted into one variable per group.
                // Only numeric frames pivot (the Windows routine reads the data column as numbers); the layout last
                // used in this analysis, else the saved setting, is the default.
                if (f.ShouldAskForGroupId && f.DataAcquisitionMode is DataAcquisitionMode.NumericReplaceMissing or DataAcquisitionMode.NumericSkipMissing) {
                    d["groupIdentifiers"] = f.GroupIdentifierMode == GroupIdentifierMode.TreatmentAndBlock ? "treatmentAndBlock" : "single";
                    d["groupsByIdentifier"] = groupsByIdentifier ?? preferences.SelectGroupsByIdentifier;
                }
                break;
            case Double2By2Parameter t:
                Grid(d, 2, 2); d["rows"] = 2; d["fixedRows"] = true; d["screen"] = true;
                d["labels"] = new[] { t.LeftColumnPrompt ?? "Column 1", t.RightColumnPrompt ?? "Column 2" };
                d["rowLabels"] = new[] { t.TopRowPrompt ?? "Row 1", t.BottomRowPrompt ?? "Row 2" }; d["rubric"] = t.RowsPrompt + " / " + t.ColumnsPrompt;
                var names = new[] { t.TopLeftName, t.BottomLeftName, t.TopRightName, t.BottomRightName };
                if (names.Any(name => Previous(name,context)?.IsDouble == true)) {
                    object cell(string name) => Previous(name,context)?.IsDouble == true ? Previous(name,context).AsDouble : null;
                    d["initial"] = new { columns = new[] {
                        new { title = t.LeftColumnPrompt ?? "Column 1", values = new[] { cell(t.TopLeftName), cell(t.BottomLeftName) } },
                        new { title = t.RightColumnPrompt ?? "Column 2", values = new[] { cell(t.TopRightName), cell(t.BottomRightName) } }
                    }};
                }
                break;
            case Double2By2ByKParameter:
                // Windows always embeds this table; it is not a worksheet-selection prompt.
                Grid(d, 2, 2); d["rows"] = 4; d["screen"] = true;
                d["labels"] = new[] { "Present", "Absent" };
                d["rubric"] = "Enter two rows per stratum: the first 2 × 2 table, then the next. All entries must be non-negative."; break;
            case SpecialParameter s:
                DescribeSpecial(s, d);
                if(s.SpecialType=="1-to-n" && context.ContainsKey(s.Name)) {var values=context[s.Name].AsDataFrame; d["rows"]=values.MaxRows;d["fixedRows"]=true;d["initial"]=FrameInput(values);}
                break;
            case PickVariablesParameter v:
                d["kind"]="selectList";d["multiple"]=v.MaximumVariables>1;d["allowNone"]=v.MinimumVariables==0;
                d["defaultValue"]=v.PreSelectVariables?Enumerable.Range(0,Math.Min(v.MinimumVariables,context[v.ParameterName].AsDataFrame.VariableCount)).ToArray():Array.Empty<int>();
                d["options"]=context[v.ParameterName].AsDataFrame.Variables.Select((item,i)=>Choice(i.ToString(),item.Title)).ToArray();break;
            case EditGridParameter e:
                var old=context[e.Source].AsDataFrame;var keys=old.FindVariable(e.KeyVariable);var vals=old.FindVariable(e.ValueVariable);
                d["kind"]="fields";d["fields"]=Enumerable.Range(0,keys.Length).Select(i=>HostAmendments.Field(i.ToString(),RoundTripNumber.ObjectText(keys.DataAsObject(i), CultureInfo.CurrentCulture),vals.DataAsObject(i),"text")).ToArray();break;
            case PickFromListParameter pick:
                d["kind"] = "selectList"; d["multiple"] = pick.AllowMultiple; d["allowNone"] = pick.IncludeNoneEntry || pick.AllowMultiple;
                d["defaultValue"] = pick.AllowMultiple || pick.IncludeNoneEntry ? Array.Empty<int>() : new[] { 0 };
                d["options"] = PickLabels(pick,context).Select((label,i) => Choice(i.ToString(),label)).ToArray(); break;
            default: throw new NotSupportedException("The Mac form for " + p.GetType().Name.Replace("Parameter", "") + " is not available yet. The method's help remains available.");
        }
        // Match Windows' inline preparer for every table kind, including specialized
        // tables reopened as follow-ons. Prepared inputs take precedence over worksheet
        // selection (Cuzick scores, log-rank scores, retained 2×2×k strata, etc.).
        if (d["kind"] as string == "grid" && previous?.AsObject is DataFrame initial) {
            d["initial"] = FrameInput(initial);
            d["rows"] = Math.Max(1, initial.MaxRows);
        }
        return d;
    }
    static string[] PickLabels(PickFromListParameter pick, ParameterBag context) {
        var variable=context[pick.Source].AsDataFrame.Variables[0];
        return variable is ClassifierVariable categories ? categories.SortedCategoryNames : Enumerable.Range(0,variable.Length).Select(i=>RoundTripNumber.ObjectText(variable.DataAsObject(i), CultureInfo.CurrentCulture)).ToArray();
    }
    static void Grid(Dictionary<string, object> d, int min, int max) { d["kind"] = "grid"; d["minColumns"] = min; d["maxColumns"] = max; d["rows"] = 12; }
    static bool SupportsWorksheetSlices(FrameParameter frame) => frame.CanSelect && frame.SelectionMode is
        DataAcquisitionMode.NumericSkipMissing or DataAcquisitionMode.NumericReplaceMissing or
        DataAcquisitionMode.CategoryReplaceMissing or DataAcquisitionMode.CategoryCombineAllColumns or DataAcquisitionMode.Text or
        DataAcquisitionMode.DateReplaceMissing or DataAcquisitionMode.NumericPreserveRows or DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows;
    static void DescribeSpecial(SpecialParameter p, Dictionary<string, object> d) {
        string[] labels = p.SpecialType switch {
            "chi-2-column" => new[] { "Successes", "Failures" }, "chi-3-column" => new[] { "Successes", "Failures", "Score" },
            "likelihood" => new[] { "+Feature", "−Feature" }, "person-time-size" => new[] { "Index events", "Index person-time", "Reference size" },
            "rr-index" => new[] { "Reference rate", "Index person-time" }, "1-to-n" => new[] { "Score" }, "scores" => new[] { "Score" }, "raters-2d" => null,
            _ => throw new NotSupportedException("The Mac form for " + p.SpecialType + " is not available yet.")
        };
        Grid(d, labels?.Length ?? 2, labels?.Length ?? 100); d["screen"] = true; if (labels != null) d["labels"] = labels;
        if (p.SpecialType == "raters-2d") d["rubric"] = "Enter a square contingency table. Each column and row represents a rating category.";
    }
    internal static double Number(JsonElement v) {
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double n) && double.IsFinite(n)) return n;
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out n) && double.IsFinite(n)) return n;
        throw new ArgumentException("Enter a finite number, using a decimal point if needed.");
    }
    internal static ParameterBag Parse(Parameter p, JsonElement input, ITemplateProcessor processor, ParameterBag context, OperationHost host) {
        if (input.ValueKind == JsonValueKind.Object && input.TryGetProperty("skip", out var skip) && skip.ValueKind == JsonValueKind.True) {
            if (p.CancelSkipsParameter == null) throw new ArgumentException("This value is required.");
            return new ParameterBag();
        }
        JsonElement slices = default;
        bool hasSlices = input.ValueKind == JsonValueKind.Object && input.TryGetProperty("slices", out slices);
        if (hasSlices && p is not FrameParameter) throw new ArgumentException("Choose a single worksheet area for this input.");
        var bag = new ParameterBag(); object value;
        switch (p) {
            case BooleanParameter: if (input.ValueKind != JsonValueKind.True && input.ValueKind != JsonValueKind.False) throw new ArgumentException("Select yes or no."); value = input.GetBoolean(); break;
            case ConfidenceIntervalParameter: var confidence = Number(input) / 100; if (confidence <= 0 || confidence >= 1) throw new ArgumentException("Confidence must be greater than 0 and less than 100 percent."); value = confidence; break;
            case DoubleParameter n: var x = Number(input); double least = n.MinimumValue(processor, context), most = n.MaximumValue(processor, context); if (x < least || x > most) throw new ArgumentException(Limits("a value", least, most, least > double.MinValue, most < double.MaxValue)); value = x; break;
            case IntegerParameter n: x = Number(input); if (x != Math.Truncate(x) || x < n.MinimumValue || x > n.MaximumValue) throw new ArgumentException(Limits("a whole number", n.MinimumValue, n.MaximumValue, n.MinimumValue > int.MinValue, n.MaximumValue < int.MaxValue)); value = (int)x; break;
            case StringParameter s: var text = input.GetString() ?? ""; if (s.MaxLength > 0 && text.Length > s.MaxLength) throw new ArgumentException("The text is too long."); value = text; break;
            case DateParameter:
                var typed = (input.ValueKind == JsonValueKind.String ? input.GetString() : input.GetRawText()).Trim();
                var moment = ReadDate(typed);
                if (moment == DateTime.MinValue) throw new ArgumentException((typed == "" ? "" : $"‘{typed}’ is neither a date nor a time. ") + "Enter a date such as 1/3/1970, a time such as 10:00, or both.");
                value = moment; break;
            case OptionParameter o: text = input.GetString(); if (!o.Options.Any(x => x.Value == text && x.AvailableIf(processor, context))) throw new ArgumentException("Choose one of the available options."); value = text; break;
            case OptionsParameter o: foreach (var option in o.Options) bag.AddInput(option.Name, input.TryGetProperty(option.Name, out var flag) && flag.GetBoolean()); return bag;
            case FrameParameter f:
                bool longLayout = IsLongLayout(input);
                WorksheetOrigin[] sliceOrigins = null;
                var reference = f.HasLength ? null : MatchedFrame(f, context);
                int? requiredRows = f.HasLength ? f.Length(processor, context) : reference?.MaxRows;
                if (hasSlices && !longLayout && !SupportsWorksheetSlices(f))
                    throw new ArgumentException("Choose a single worksheet area for this input.");
                // As on Windows, the number of columns and, for regression predictors, their rows are checked before any column
                // is read, so a selection is asked for again before any question about dummy coding (ReadFrame asks as it reads).
                if (!longLayout && input.ValueKind == JsonValueKind.Object && input.TryGetProperty("columns", out var chosen)
                    && chosen.ValueKind == JsonValueKind.Array && chosen.GetArrayLength() > 0) {
                    if (chosen.GetArrayLength() < f.MinimumColumns(processor, context) || chosen.GetArrayLength() > f.MaximumColumns(processor, context))
                        throw new ArgumentException($"Choose {f.MinimumColumns(processor, context)} to {f.MaximumColumns(processor, context)} columns.");
                    if (hasSlices) sliceOrigins = SelectedSliceOrigins(input, f.SelectionMode, chosen.EnumerateArray().ToArray(), slices);
                    if (reference != null && f.CanSelect) requiredRows = MatchedLength(reference, input, chosen, sliceOrigins, context, host);
                    if (f.SelectionMode == DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows && reference != null)
                        input = CheckPredictorRows(input, reference, requiredRows.Value, ref sliceOrigins);
                }
                // A selection made in the worksheet can run past the data. Values typed into a table end together, as its last filled row does.
                bool fromWorksheet = !longLayout && f.CanSelect && IsWorksheetSelection(input);
                var frame = longLayout ? PivotLongFrame(input, f, processor, context, host) : ReadFrame(input, f.SelectionMode, host,
                    f.Operation?.Name == "ControlPlot" && f.Name == "X", codingRows: CoxCodingRows(f, context), sliceOrigins: sliceOrigins, endAtData: fromWorksheet,
                    keptRows: !fromWorksheet || requiredRows is not int fixedRows ? 0 : f.SelectionMode == DataAcquisitionMode.Text ? fixedRows
                        : reference != null ? Math.Min(fixedRows, RowsWithDataBefore(reference, context)) : 0);
                var count = longLayout ? frame.VariableCount : input.GetProperty("columns").GetArrayLength();
                if (count < f.MinimumColumns(processor, context) || count > f.MaximumColumns(processor, context)) throw new ArgumentException($"Choose {f.MinimumColumns(processor, context)} to {f.MaximumColumns(processor, context)} columns.");
                // Windows ProcessCellArrayNumericSkipMissing: where missing values are left out, a column without a number is refused.
                if (!longLayout && f.SelectionMode == DataAcquisitionMode.NumericSkipMissing && frame.MinRows == 0) throw new ArgumentException("You must select numerical data for this function");
                if (fromWorksheet && EndsAtData(f.SelectionMode)) LeaveOutBlankColumns(frame, f.MinimumColumns(processor, context), f.MaximumColumns(processor, context));
                // Windows GridSelectionProcessor.GetCellEqual: when an earlier input fixes the number of rows, every column must have it;
                // when nothing does, columns that must be equally long and are not can be padded with missing data, if the user agrees.
                // Where a blank cell is refused, or the operation says so (end-with-data), the empty cells below the last value are not part of the data:
                // of a table as a whole, and otherwise of each column.
                if (fromWorksheet && requiredRows == null && f.PreserveRowAlignment) {
                    bool refused = f.Validators?.Any(v => v.ValidatorName == "NoMissingData") == true;
                    if (refused || f.EndsWithData) EndWithData(frame, input, refused || f.ColumnsAreSameLength);
                }
                if (fromWorksheet && requiredRows == null && f.ColumnsAreSameLength && frame.MinRows < frame.MaxRows)
                    EndAfter(frame, frame.MinRows, input);
                if (requiredRows is int needed) {
                    if (fromWorksheet && frame.MinRows >= needed && frame.MaxRows > needed) EndAfter(frame, needed, input);
                    // Text and categories end at their last entry when they are read. The earlier selections end there too, if nothing stands below in them.
                    else if (fromWorksheet && reference != null && frame.MaxRows < needed && frame.MinRows == frame.MaxRows && MatchedRows(frame) is int[] own
                        && MatchedRows(reference) is int[] all && own.AsSpan().SequenceEqual(all.AsSpan(0, own.Length)) && EndingWith(reference, own.Length, context, host) != null)
                        needed = own.Length;
                    if (f.SelectionMode == DataAcquisitionMode.Text && reference != null && LabelsEveryNumber(frame, needed, reference)) PadLabels(frame, needed);
                    if (frame.MinRows != needed || frame.MaxRows != needed) throw new ArgumentException(RowCountMessage(needed, frame.MinRows, frame.MaxRows)
                        + (HeadingReadFromData(frame, reference) is int headingRow and >= 0 ? Formatting.HeadingRowHint(headingRow) : string.Empty));
                    if (reference != null) CheckSelectedRows(f, frame, reference, needed);
                    if (fromWorksheet && reference != null && MatchedRows(reference) != null) EndOriginsAfter(frame, needed, input);
                } else if (f.ColumnsAreSameLength && frame.MinRows != frame.MaxRows) {
                    if (!fromWorksheet && !longLayout) throw new ArgumentException("Columns must have the same number of rows. Use * for missing observations.");
                    if (host?.ConfirmWorksheetPadding() != true)
                        throw new ArgumentException("The groups have different numbers of observations. Choose groups of equal size, or accept padding with missing data.");
                    int longest = frame.MaxRows;
                    foreach (var variable in frame.Variables.Where(v => v.Length < longest)) {
                        if (variable.Origin is WorksheetOrigin origin) origin.WasPadded = true;
                        variable.EnsureLengthAndPadWithMissing(longest);
                    }
                }
                value = frame; break;
            case Double2By2Parameter t:
                var cells = ReadFrame(input, DataAcquisitionMode.NumericReplaceMissing); if (cells.VariableCount != 2 || cells.MinRows != 2 || cells.MaxRows != 2) throw new ArgumentException("Enter all four values in the 2 × 2 table.");
                string[] names = { t.TopLeftName, t.TopRightName, t.BottomLeftName, t.BottomRightName };
                for (int r = 0; r < 2; r++) for (int c = 0; c < 2; c++) { x = ((DoubleVariable)cells.Variables[c]).Data[r]; if (x < 0 || x == Constant.MISSING) throw new ArgumentException("All four values must be non-negative."); bag.AddInput(names[r * 2 + c], x); } return bag;
            case Double2By2ByKParameter:
                frame = ReadFrame(input, DataAcquisitionMode.NumericReplaceMissing);
                if (frame.VariableCount != 2 || frame.MinRows != frame.MaxRows || frame.MaxRows % 2 != 0 || frame.MaxRows < 2 || frame.Variables.Cast<DoubleVariable>().Any(v => v.Data.Any(n => n < 0 || n == Constant.MISSING))) throw new ArgumentException("Enter two complete rows per stratum, with two non-negative values in each row."); value = frame; break;
            case SpecialParameter s:
                frame = ReadFrame(input, DataAcquisitionMode.NumericReplaceMissing);
                var spec = new Dictionary<string, object>(); DescribeSpecial(s, spec); int min = (int)spec["minColumns"], max = (int)spec["maxColumns"];
                if (frame.VariableCount < min || frame.VariableCount > max) throw new ArgumentException($"Enter {min} columns.");
                if (frame.Variables.Cast<DoubleVariable>().Any(v => v.Data.Any(n => n == Constant.MISSING))) throw new ArgumentException("Complete every cell; missing values are not allowed in this table.");
                if (s.SpecialType == "raters-2d" && frame.MaxRows != frame.VariableCount) throw new ArgumentException("The table must have the same number of rows and columns.");
                value = frame; break;
            case PickVariablesParameter v:
                var indices=input.EnumerateArray().Select(x=>x.GetInt32()).ToArray();if(indices.Length<v.MinimumVariables||indices.Length>v.MaximumVariables||indices.Distinct().Count()!=indices.Length||indices.Any(i=>i<0||i>=context[v.ParameterName].AsDataFrame.VariableCount))throw new ArgumentException("Choose the required number of variables.");value=indices;break;
            case EditGridParameter e:
                var old=context[e.Source].AsDataFrame;var keys=old.FindVariable(e.KeyVariable);var replacement=new StringVariable(Enumerable.Range(0,keys.Length).Select(i=>input.GetProperty(i.ToString()).GetString()).ToArray(),e.ValueVariable);
                var edited=new DataFrame();foreach(var v in old.Variables)edited.Variables.Add(v.Title==e.ValueVariable?replacement:v);value=edited;break;
            case PickFromListParameter pick:
                var flags = new bool[PickLabels(pick,context).Length]; foreach (var index in input.EnumerateArray()) { int i = index.GetInt32(); if (i < 0 || i >= flags.Length) throw new ArgumentException("Invalid selection."); flags[i] = true; }
                // Windows omits the parameter for the single-choice '(none)' entry.
                // Universal agreement distinguishes that from a reference standard.
                if (!pick.AllowMultiple && pick.IncludeNoneEntry && !flags.Any(x=>x)) return bag;
                if (!pick.AllowMultiple && (flags.Count(x => x) > 1 || !pick.IncludeNoneEntry && !flags.Any(x => x))) throw new ArgumentException("Select an item from the list."); value = flags; break;
            default: throw new NotSupportedException("This input form is not available yet.");
        }
        bag.AddInput(p.Name, value); return bag;
    }
    // Windows's words (5.3.5 and later) for a selection without the number of rows that an earlier input fixed. They are copied
    // from GridSelectionProcessor.GetCellEqual, which is not compiled here; Tests/test_two_way_repeats.py compares them with the
    // pinned file. `fewest` and `most` are the rows of the shortest and the longest column selected.
    internal static string RowCountMessage(int required, int fewest, int most) =>
        Formatting.ERRCOLON + $"each selected column must provide {required} data rows. This selection provides "
        + (fewest == most ? $"{fewest} rows" : $"{fewest} to {most} rows per column")
        + ".\r\n\r\nSelect matching row ranges, checking their first and last rows and any blank or hidden rows.";
    // Windows 5.3.35 (6d5d97ee, 69d0f55c and 03af52b6) and 5.3.36 (ca83bf01): each selection that an analysis matches row by
    // row to an earlier one (its template names the selection whose length it must have) must provide that selection's data
    // rows: x for y, weights, exposure, events or deaths for times, totals, strata, groups, case-control indicators, the counts
    // of each study of a meta-analysis, the labels of plotted values. In 5.3.35 this held for five regressions; since 5.3.36
    // for every such selection of every template (144 selections of 67 analyses), with no list of analyses.
    // First it must provide as many; then, where the worksheet rows of both are known, the same rows, so that a range one row
    // out cannot pass the count with every value beside the wrong row. The predictors that may be coded are checked before
    // any column is read, so before any question about dummy coding (CheckPredictorRows); every other matched selection after
    // the count (CheckSelectedRows, Windows GridSelectionProcessor.MatchesWorksheetRows and MismatchedRowsMessage).
    // The reference is the first variable of the first earlier frame named by same-length-as that has as many values as that
    // frame has rows and a worksheet origin. Rows are compared by number, on any sheet. Unknown rows (typed data, padded
    // values) leave the count alone to decide. Typed predictors have no worksheet column to name, so their count is refused
    // as any other selection's.
    static DataFrame MatchedFrame(FrameParameter f, ParameterBag context) {
        if (f.SameLengthAsParameter != null)
            foreach (string name in f.SameLengthAsParameter)
                if (context.TryGetValue(name, out var earlier) && earlier != null) return earlier.HasData && earlier.IsDataFrame ? earlier.AsDataFrame : null;
        return null;
    }
    // Windows GridSelectionProcessor.LabelsEveryNumber and RowsWithNumbers (5.4.19): labels fit numbers that were selected past their
    // last row when they go at least as far as the last number and, where the worksheet rows of both are known, start with the first.
    // The rows after them have no number to label, and their labels are empty, as a blank cell is read.
    static bool LabelsEveryNumber(DataFrame labels, int required, DataFrame numbers) {
        int last = RowsWithNumbers(numbers);
        int[] rows = MatchedRows(numbers);
        return last > 0 && labels.Variables.All(v => v.Length >= last && v.Length < required
            && !(rows != null && v.Origin is WorksheetOrigin origin && MatchingRows(origin, v.Length) is int[] own && !own.AsSpan().SequenceEqual(rows.AsSpan(0, v.Length))));
    }
    static int RowsWithNumbers(DataFrame frame) => frame.Variables.All(v => v is DoubleVariable)
        ? frame.Variables.Cast<DoubleVariable>().Select(v => Array.FindLastIndex(v.Data, n => n != Constant.MISSING) + 1).DefaultIfEmpty(0).Max() : 0;
    static void PadLabels(DataFrame labels, int required) {
        foreach (var variable in labels.Variables) {
            int length = variable.Length;
            if (variable.Origin is WorksheetOrigin origin) origin.WasPadded = true;
            variable.EnsureLengthAndPadWithMissing(required);
            if (variable is StringVariable text) Array.Fill(text.Data, string.Empty, length, required - length);
        }
    }
    // A label, category or numeric column can be read only to its last entry. Its origin still describes the entire selection,
    // including any trailing blanks and hidden rows. Compare the visible rows actually read, also when this was the first selection.
    // Never infer positions for a reader that drops observations within the column, or for values added by padding.
    static int[] MatchingRows(WorksheetOrigin origin, int length) {
        var rows = WorksheetDataRows(origin, length);
        if (rows != null || length < 1 || origin == null || origin.WasPadded ||
            origin.Mode is not (DataAcquisitionMode.Text or DataAcquisitionMode.CategoryReplaceMissing or DataAcquisitionMode.NumericReplaceMissing)) return rows;
        int selected = origin.DataRowIndices?.Length ?? origin.Rows - (origin.HasTitle ? 1 : 0);
        return selected > length ? WorksheetDataRows(origin, selected)?[..length] : null;
    }
    static int[] MatchedRows(DataFrame matched) =>
        MatchingRows(matched.Variables.FirstOrDefault(v => v.Length == matched.MaxRows && v.Origin is WorksheetOrigin)?.Origin as WorksheetOrigin, matched.MaxRows);
    // The zero-based row read as the heading of a column whose data rows are known, or -1 (Windows WorksheetHeadingRow, the nearest
    // visible selected row above the data). On the Mac a heading that is counted in is always the first row of the range; the rows
    // between it and the data are hidden.
    internal static int HeadingRow(WorksheetOrigin origin, int[] rows) => origin != null && origin.HasTitle && rows.Length > 0 && rows[0] > origin.TopRow ? origin.TopRow : -1;
    // The zero-based worksheet row that was read as the heading of the column that this selection is matched to, where every column of
    // the selection has it as its first row of data; otherwise -1 (Windows 5.4.25, GridSelectionProcessor.HeadingReadFromData).
    static int HeadingReadFromData(DataFrame frame, DataFrame matched) {
        if (matched == null || frame.VariableCount == 0) return -1;
        var origin = matched.Variables.FirstOrDefault(v => v.Length == matched.MaxRows && v.Origin is WorksheetOrigin)?.Origin as WorksheetOrigin;
        if (WorksheetDataRows(origin, matched.MaxRows) is not int[] required) return -1;
        int heading = HeadingRow(origin, required);
        return heading >= 0 && frame.Variables.All(v => WorksheetDataRows(v.Origin as WorksheetOrigin, v.Length) is int[] rows && rows[0] == heading) ? heading : -1;
    }
    // Selections of the same rows need not end at the same row where the cells below are empty: one of them can be a whole column, or can have been
    // dragged past its last value (Windows 5.4.22, CellArrayProcessor.EndTogether). This gives the rows that the new selection has to provide: its own,
    // when all the earlier ones can end with it, and otherwise those of the earlier ones. Nothing is changed before the answer has passed every
    // check (Commit). Whether it starts in the same row is checked afterwards, with the rows in the message.
    static int MatchedLength(DataFrame matched, JsonElement input, JsonElement columns, WorksheetOrigin[] slices, ParameterBag context, OperationHost host) {
        int original = matched.MaxRows;
        int rows = columns.EnumerateArray().Min(c => c.GetProperty("values").GetArrayLength());
        if (rows < 1 || rows >= original) return original;
        var origins = slices ?? WorksheetOrigins(input, DataAcquisitionMode.NumericPreserveRows, columns.GetArrayLength());
        if (origins == null) return original;
        for (int i = 0; i < origins.Length; ++i)
            if (WorksheetDataRows(origins[i], columns[i].GetProperty("values").GetArrayLength()) == null) return original;
        return EndingWith(matched, rows, context, host) == null ? original : rows;
    }
    // The earlier selections that end with a later one after so many of its rows: those with a column as long as the one that it is matched to, from the
    // same worksheet rows (Windows GridSelectionProcessor.MatchedTo and CellArrayProcessor.CanEndAfter). Null where one of them cannot end there: it has a
    // value or a typed * below, or it was typed or worked out from the others, so that it has no cells of its own.
    static List<DataFrame> EndingWith(DataFrame matched, int rows, ParameterBag context, OperationHost host) {
        int length = matched.MaxRows;
        if (host == null || rows < 1 || rows >= length || MatchedRows(matched) is not int[] places) return null;
        var ending = new List<DataFrame>();
        foreach (var variable in context.Pairs.Select(p => p.Value).Where(v => v is { IsDataFrame: true }).SelectMany(v => v.AsDataFrame.Variables).Where(v => v.Length == length)) {
            if (WorksheetDataRows(variable.Origin as WorksheetOrigin, length) is not int[] own) return null;
            if (!own.AsSpan().SequenceEqual(places) || ending.Any(frame => Holds(frame, variable))) continue;
            var (selected, input) = host.WorksheetSelections.Find(s => Holds(s.frame, variable));
            if (selected == null || !input.GetProperty("columns").EnumerateArray().All(c => EmptyAfter(c.GetProperty("values"), rows))) return null;
            ending.Add(selected);
        }
        return ending;
    }
    static bool Holds(DataFrame frame, IVariable variable) => frame.Variables.Any(v => ReferenceEquals(v, variable));
    // The rows in which the columns selected so far have data beside a further column of categories: a blank cell at its end is a missing category
    // down to there, as one above it is (Windows 5.4.35, CellArrayProcessor.PreprocessCellArrayCategoryReplaceMissing). None if one of them was typed.
    static int RowsWithDataBefore(DataFrame matched, ParameterBag context) {
        var selected = context.Pairs.Select(p => p.Value).Where(v => v is { IsDataFrame: true }).SelectMany(v => v.AsDataFrame.Variables)
            .Where(v => v.Length == matched.MaxRows).Distinct().ToArray();
        return selected.Length > 0 && selected.All(v => v.Origin is WorksheetOrigin) ? ParameterBag.RowsWithData(selected) : 0;
    }
    static void CheckSelectedRows(FrameParameter f, DataFrame frame, DataFrame matched, int required) {
        if (f.SameLengthAsParameter is not { Count: > 0 } || f.SelectionMode == DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows) return;
        if (required < 1 || MatchedRows(matched) is not int[] requiredRows) return;
        foreach (var variable in frame.Variables)
            if (variable.Origin is WorksheetOrigin origin && variable.Length == required && MatchingRows(origin, variable.Length) is int[] rows && !rows.AsSpan().SequenceEqual(requiredRows.AsSpan(0, required)))
                throw new ArgumentException(Formatting.SelectedRowsMessage(origin.Column, HeadingRow(origin, rows), rows[0], rows[^1], requiredRows[0], requiredRows[required-1]));
    }
    static JsonElement CheckPredictorRows(JsonElement input, DataFrame matched, int required, ref WorksheetOrigin[] sliceOrigins) {
        if (required < 1) return input;
        bool trimmed = false;
        int[] requiredRows = MatchedRows(matched);
        var columns = input.GetProperty("columns");
        var origins = sliceOrigins ?? WorksheetOrigins(input, DataAcquisitionMode.NumericPreserveRows, columns.GetArrayLength());
        int i = 0;
        foreach (var column in columns.EnumerateArray()) {
            var origin = origins?[i++];
            if (column.ValueKind != JsonValueKind.Object || !column.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Array) continue;
            int length = values.GetArrayLength();
            // Resolve every worksheet column before a coding question. An empty suffix may
            // shorten a selection but cannot repair its starting row or move an interior gap.
            if (length > required && WorksheetDataRows(origin, length) is int[] places && EmptyAfter(values, required)) {
                ShortenOrigin(origin, places, required);
                length = required;
                trimmed = true;
            }
            if (length != required) {
                if (origin != null) throw new ArgumentException(Formatting.PredictorRowCountMessage(origin.Column, length, required));
                var counts = columns.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object && c.TryGetProperty("values", out var v) && v.ValueKind == JsonValueKind.Array).Select(c => c.GetProperty("values").GetArrayLength()).ToArray();
                throw new ArgumentException(RowCountMessage(required, counts.Min(), counts.Max()));
            }
            if (requiredRows != null && WorksheetDataRows(origin, length) is int[] rows && !rows.AsSpan().SequenceEqual(requiredRows.AsSpan(0, required)))
                throw new ArgumentException(Formatting.PredictorRowsMessage(origin.Column, HeadingRow(origin, rows), rows[0], rows[^1], requiredRows[0], requiredRows[required-1]));
        }
        if (!trimmed) return input;
        sliceOrigins = origins;
        return TrimWorksheetData(input, required);
    }
    // The zero-based worksheet rows of a column's data values, in order, or null when its origin cannot say: no worksheet range,
    // padded values, or hidden rows that were not mapped when the values were read (Windows CellArrayProcessor.WorksheetDataRows,
    // 69d0f55c and ca83bf01). Windows finds the visible rows of matched sets read with hidden rows again on the predictor's
    // sheet; the Mac records the physical data rows at acquisition. As on Windows, a column read
    // without keeping its rows aligned (NumericReplaceMissing, Variant, categories) is placed by the first data row recorded with its
    // origin (WorksheetOrigins), the row-aligned numeric readers and the category and text readers by their range, and the
    // rows of any other reader (one that drops missing values, among others) are not known.
    internal static int[] WorksheetDataRows(WorksheetOrigin origin, int length) {
        if (origin == null || origin.WasPadded || origin.TopRow < 0 || origin.Rows < 1 || length < 1) return null;
        if (origin.DataRowIndices != null) return origin.DataRowIndices.Length == length ? origin.DataRowIndices : null;
        if (origin.FirstDataRow >= 0) {
            if (origin.WasFiltered || origin.FirstDataRow < origin.TopRow || (long)origin.FirstDataRow + length > (long)origin.TopRow + origin.Rows) return null;
            return Enumerable.Range(origin.FirstDataRow, length).ToArray();
        }
        if (!HeadingIsFirstSelectedRow(origin.Mode) || origin.WasFiltered) return null;
        int first = origin.TopRow + (origin.HasTitle ? 1 : 0);
        if ((long)origin.TopRow + origin.Rows - first != length) return null;
        return Enumerable.Range(first, length).ToArray();
    }
    // Windows CellArrayProcessor.HeadingIsFirstSelectedRow: the row-aligned numeric readers and the category and text readers.
    static bool HeadingIsFirstSelectedRow(DataAcquisitionMode mode) => mode is DataAcquisitionMode.NumericPreserveRows
        or DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows or DataAcquisitionMode.GroupIdentifiers
        or DataAcquisitionMode.CategoryReplaceMissing or DataAcquisitionMode.CategoryCombineAllColumns or DataAcquisitionMode.Text;
    // Incomplete time or event rows cannot introduce a Cox predictor category.
    static bool[] CoxCodingRows(FrameParameter parameter, ParameterBag context) {
        if (parameter.Name != "predictors" || parameter.SelectionMode != DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows ||
            !context.TryGetValue("times", out var times) || times?.AsDataFrame?.Variables[0] is not DoubleVariable t ||
            !context.TryGetValue("events", out var events) || events?.AsDataFrame?.Variables[0] is not DoubleVariable e)
            return null;
        var usable = new bool[Math.Min(t.Length, e.Length)];
        for (int row = 0; row < usable.Length; row++)
            usable[row] = t.Data[row] != Constant.MISSING && e.Data[row] != Constant.MISSING;
        return usable;
    }
    // Append only after validation, so retrying a rejected selection cannot duplicate columns.
    internal static void Commit(Parameter p, ParameterBag filled, ParameterBag context, OperationHost host = null, JsonElement input = default) {
        if (host != null && p is FrameParameter selected && filled.TryGetValue(p.Name, out var answer) && answer.IsDataFrame) {
            var frame = answer.AsDataFrame;
            var reference = selected.HasLength ? null : MatchedFrame(selected, context);
            // The snapshots of the cells stay as they were read. RunRecord writes the columns as they end here, with their rows and hashes.
            if (reference != null && frame.MaxRows < reference.MaxRows && EndingWith(reference, frame.MaxRows, context, host) is { } earlier)
                Shorten(earlier.SelectMany(e => e.Variables), frame.MaxRows);
            if (selected.CanSelect && IsWorksheetSelection(input) && !IsLongLayout(input)) host.Took(frame, input);
        }
        if (p is FrameParameter f && !string.IsNullOrEmpty(f.AppendToFrame) && filled.ContainsKey(f.Name)) {
            var target = context.ContainsKey(f.AppendToFrame) ? context[f.AppendToFrame].AsDataFrame : new DataFrame();
            foreach (var variable in filled[f.Name].AsDataFrame.Variables) target.Variables.Add(variable); if (!context.ContainsKey(f.AppendToFrame)) filled.AddInput(f.AppendToFrame, target);
        }
    }
    // Windows ends the columns of a worksheet selection where their data end (StatsDirectUI/UI/CellArrayProcessor.cs, ProcessCellArray),
    // so one that runs past them (Edit > Select All, a rectangle or a last row beyond the data) pads neither the analysis nor its record:
    // - numbers with missing values (NumericReplaceMissing), text, and columns of either: each column at its own last entry. A missing
    //   value marked * is an entry, so it keeps its row;
    // - dates: the same, but a cell marked * holds no date and does not keep its row;
    // - text with its formulas or without titles: every column at the last entry of the longest;
    // - categories: every column at the last category in any of them, or at its own last row where that comes first.
    // The other modes are not cut here (see EndAfter). NumericPreserveRows, NumericCodingTextToDummiesPreserveRows and CategoryCombineAllColumns keep every
    // selected row, since other selections are placed beside them row by row; NumericSkipMissing and GroupIdentifiers leave out every
    // missing value, wherever it is.
    internal static bool EndsAtData(DataAcquisitionMode mode) => mode is DataAcquisitionMode.NumericReplaceMissing or DataAcquisitionMode.Text
        or DataAcquisitionMode.CategoryReplaceMissing or DataAcquisitionMode.DateReplaceMissing or DataAcquisitionMode.TextWithFormulae
        or DataAcquisitionMode.TextNoTitles or DataAcquisitionMode.Variant or DataAcquisitionMode.NumericCodingTextToCategories
        or DataAcquisitionMode.NumericCodingTextToDummies;
    // A typed missing marker, zero and whitespace are entries. Trim only empty cells.
    static bool EmptyAfter(JsonElement cells, int rows) => cells.GetArrayLength() <= rows ||
        cells.EnumerateArray().Skip(rows).All(v => v.ValueKind == JsonValueKind.Null || v.ValueKind == JsonValueKind.String && v.GetString() == "");

    static void ShortenOrigin(WorksheetOrigin origin, int[] places, int rows) {
        origin.Rows = places[rows - 1] - origin.TopRow + 1;
        if (origin.DataRowIndices != null) origin.DataRowIndices = places[..rows];
    }

    // Called only after validating the original ranges and every excess cell. Keep the
    // selected ranges and worksheet snapshot as provenance, trim the working columns
    // before any coding or grouping, and record the actual values used in reports.
    internal static JsonElement TrimWorksheetData(JsonElement input, int rows) {
        object Shorter(JsonElement column) => column.GetProperty("values").GetArrayLength() <= rows ? column
            : column.EnumerateObject().ToDictionary(p => p.Name, p => p.Name is "values" or "serials" ? (object)p.Value.EnumerateArray().Take(rows) : p.Value);
        return JsonSerializer.SerializeToElement(input.EnumerateObject().ToDictionary(p => p.Name,
            p => p.Name is "columns" or "groupIdentifiers" or "blockIdentifiers" or "outcomeColumns"
                ? (object)p.Value.EnumerateArray().Select(Shorter) : p.Value));
    }

    // Windows GridSelectionProcessor.EndAfter for the modes that keep every selected row: the frame ends after
    // `rows` when the worksheet cells below them are empty. With a value or a typed * below, it stays as it is, and is refused as before.
    internal static void EndAfter(DataFrame frame, int rows, JsonElement input) => EndAfter(WithCells(frame, input), rows);
    static void EndAfter((IVariable Variable, JsonElement Cells)[] columns, int rows) {
        if (rows < 1 || columns.Any(c => c.Variable.Length > rows && (WorksheetDataRows(c.Variable.Origin as WorksheetOrigin, c.Variable.Length) == null || !EmptyAfter(c.Cells, rows)))) return;
        Shorten(columns.Select(c => c.Variable), rows);
    }
    // Categories and labels end when they are read. The rows that are recorded for them end there too, where the cells below are empty, as those of
    // the numbers that they go with (Windows CellArrayProcessor.EndTogether).
    static void EndOriginsAfter(DataFrame frame, int rows, JsonElement input) {
        foreach (var (variable, cells) in WithCells(frame, input))
            if (variable.Origin is WorksheetOrigin origin && variable.Length == rows && cells.GetArrayLength() > rows && EmptyAfter(cells, rows)
                && WorksheetDataRows(origin, cells.GetArrayLength()) is int[] places) ShortenOrigin(origin, places, rows);
    }
    // At the last value in any column of a table, or at the last one of each column.
    static void EndWithData(DataFrame frame, JsonElement input, bool asTable) {
        var columns = WithCells(frame, input);
        foreach (var together in asTable ? new[] { columns } : columns.Select(column => new[] { column })) EndAfter(together, ParameterBag.RowsWithData(together.Select(c => c.Variable).ToArray()));
    }
    // The columns with the cells that they were read from: none if the frame has other columns than the answer.
    static (IVariable Variable, JsonElement Cells)[] WithCells(DataFrame frame, JsonElement input) {
        var cells = input.GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("values")).ToArray();
        return cells.Length == frame.VariableCount ? frame.Variables.Zip(cells).ToArray() : Array.Empty<(IVariable, JsonElement)>();
    }
    // Whether every earlier selection can end with a new one, which starts in the same row and ends before them: their cells below its end are empty.
    internal static bool EndWith(DataFrame frame, IEnumerable<(DataFrame frame, JsonElement input)> earlier) => MatchedRows(frame) is int[] own
        && earlier.All(e => MatchedRows(e.frame) is int[] rows && rows.Length >= own.Length && own.AsSpan().SequenceEqual(rows.AsSpan(0, own.Length))
            && e.input.GetProperty("columns").EnumerateArray().All(c => EmptyAfter(c.GetProperty("values"), own.Length)));
    // Ends each longer column after so many rows. Columns coded from one selected column can share its origin, so every column's rows are found first.
    internal static void Shorten(IEnumerable<IVariable> variables, int rows) {
        var longer = variables.Where(v => v.Length > rows).Select(v => (variable: v, origin: v.Origin as WorksheetOrigin, places: WorksheetDataRows(v.Origin as WorksheetOrigin, v.Length)))
            .Where(column => column.places != null).ToArray();
        foreach (var (variable, origin, places) in longer) {
            variable.TruncateDataToLength(rows);
            ShortenOrigin(origin, places, rows);
        }
    }
    // An answer read from the worksheet says which rows it came from: one range for every column, or a slice for each of them.
    internal static bool IsWorksheetSelection(JsonElement input) => input.ValueKind == JsonValueKind.Object
        && (input.TryGetProperty("slices", out _) || input.TryGetProperty("range", out var range) && range.ValueKind == JsonValueKind.Object);
    // As on Windows (#1131), a selected column without any data is left out when another has some. When too few are left, the selection
    // is asked for again.
    internal static void LeaveOutBlankColumns(DataFrame frame, int minimum, int maximum) {
        int selected = frame.VariableCount;
        if (selected < 2) return;
        for (int i = selected - 1; i >= 0; i--) if (frame.Variables[i].Length == 0) frame.Variables.RemoveAt(i);
        int withData = frame.VariableCount;
        if (withData < selected && withData < minimum) throw new ArgumentException(TooFewColumnsMessage(minimum, maximum, withData, selected));
    }
    // Windows's words (5.4.19, frmSpreadsheetGear.cs, which is not compiled here; Tests/test_shared_engine_update.py compares them with
    // the pinned file).
    internal static string TooFewColumnsMessage(int minimum, int maximum, int withData, int selected) =>
        Formatting.ERRCOLON + "you must select " + minimum + " columns" + (minimum == maximum ? "" : " or more") + " that have data, but "
        + (withData == 1 ? "only one" : "only " + withData) + " of the " + selected + " that you selected has data.";
    // reread: the columns a record points to are read again for an R script, without a host: the dummy-coding prompts are not
    // asked (a pointer frame was recorded 1:1 only when the coding was declined, so the declined result is the recorded one).
    // endAtData: the columns are those of a worksheet selection, so each ends where Windows ends it (EndsAtData). Without it, a frame
    // that says it preserves its rows keeps every row it was given, as entered data and the hosts that place rows themselves need.
    // keptRows: the rows of labels or categories that are not left out for a blank cell at the end, because they belong to other columns.
    internal static DataFrame ReadFrame(JsonElement input, DataAcquisitionMode mode, OperationHost host = null, bool sequenceDates = false, bool reread = false, bool[] codingRows = null, WorksheetOrigin[] sliceOrigins = null, bool endAtData = false, int keptRows = 0) {
        if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty("columns", out var cols) || cols.ValueKind != JsonValueKind.Array || cols.GetArrayLength() == 0) throw new ArgumentException("Choose worksheet columns or enter data in the table.");
        var originMode = mode == DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows ? DataAcquisitionMode.NumericPreserveRows : mode;
        bool alignedMixed = mode == DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows;
        // Numeric mixed selections record mode 108 after their coding decision; rereads must retain its missing markers.
        bool acceptMissingMarkers = alignedMixed || reread && mode == DataAcquisitionMode.NumericPreserveRows;
        bool preserveAlignment = mode is DataAcquisitionMode.NumericPreserveRows or DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows;
        endAtData = endAtData && EndsAtData(mode);
        if (mode == DataAcquisitionMode.NumericPreserveRows) mode = DataAcquisitionMode.NumericReplaceMissing;
        if (alignedMixed) mode = DataAcquisitionMode.NumericCodingTextToDummies;
        bool directOrigins = true;
        bool CanCode(int row) => codingRows == null || row < codingRows.Length && codingRows[row];
        var frame = new DataFrame { Name = OriginText(input, "source") ?? "Entered data" };
        if(mode==DataAcquisitionMode.CategoryCombineAllColumns) {
            // Matched categorical rows keep their positions; missing patterns never create a category.
            var parts=cols.EnumerateArray().Select(c=>Named(c,c.GetProperty("values").EnumerateArray().Select(v=>v.ValueKind==JsonValueKind.Null?"":v.ToString().Trim()).ToArray())).ToArray();
            var combined=new ClassifierVariable {Title=string.Join(", ",cols.EnumerateArray().Select(c=>c.GetProperty("title").GetString())),Data=Enumerable.Repeat(Constant.MISSING,parts.Max(c=>c.Length)).ToArray()};
            var patterns=new Dictionary<string,Group>();
            for(int r=0;r<combined.Length;r++) {
                var row=parts.Select(c=>r<c.Length?c[r]:"").ToArray();
                if(row.Any(s=>s==""||s=="*"||s==Formatting.MISSINGLABEL)) continue;
                string pattern=string.Join(", ",row);
                if(!patterns.TryGetValue(pattern,out var group)) {group=new Group(pattern,patterns.Count);patterns.Add(pattern,group);}
                group.NBin++;combined.Data[r]=group.Id;
            }
            combined.Groups=patterns.Values.ToList();frame.Variables.Add(combined);
            // Columns that are read together row by row must come from the same rows, so areas are for one column (as every template has it).
            if(sliceOrigins==null) AttachOrigins(input,frame,originMode);
            else if(sliceOrigins.Length==1) combined.Origin=sliceOrigins[0];
            else throw new ArgumentException("Choose a single worksheet area for this input.");
            if(frame.MaxRows==0)throw new ArgumentException("Enter at least one observation.");
            return frame;
        }
        // The rows of the longest column up to its last cell with an entry (for categories, * is a missing category and not an entry).
        int CommonEnd(bool markIsMissing) => cols.EnumerateArray().Max(c => c.GetProperty("values").EnumerateArray()
            .Select((v, r) => new { text = v.ToString().Trim(), row = r + 1 })
            .Where(cell => cell.text != "" && !(markIsMissing && cell.text == "*")).Select(cell => cell.row).DefaultIfEmpty(0).Max());
        int categoryLength = mode == DataAcquisitionMode.CategoryReplaceMissing
            ? Math.Max(CommonEnd(true), Math.Min(keptRows, cols.EnumerateArray().Max(c => c.GetProperty("values").GetArrayLength()))) : 0;
        int commonTextEnd = endAtData && mode is DataAcquisitionMode.TextWithFormulae or DataAcquisitionMode.TextNoTitles ? CommonEnd(false) : 0;
        int sourceIndex = 0;
        foreach (var col in cols.EnumerateArray()) {
            WorksheetOrigin slice = sliceOrigins?[sourceIndex++];
            bool sourceEquivalent = true;
            void AddVariable(IVariable variable) {
                if (sourceEquivalent && slice != null) variable.Origin = slice;
                frame.Variables.Add(variable);
            }
            string title = col.TryGetProperty("title", out var label) ? label.GetString() : "Column " + (frame.VariableCount + 1);
            var texts = col.GetProperty("values").EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Null ? "" : v.ToString().Trim()).ToArray();
            // Trim only genuinely empty tail cells; '*' deliberately retains a missing final observation, except of dates, where it holds none.
            int length = texts.Length;
            bool preserveRows = preserveAlignment || sliceOrigins != null || input.TryGetProperty("preserveRows", out var preserve) && preserve.ValueKind == JsonValueKind.True;
            if (commonTextEnd > 0) length = Math.Min(length, commonTextEnd);
            else if (endAtData && mode != DataAcquisitionMode.CategoryReplaceMissing || !preserveRows)
                while (length > (mode == DataAcquisitionMode.Text ? keptRows : 0) && (texts[length - 1] == "" || endAtData && mode == DataAcquisitionMode.DateReplaceMissing && texts[length - 1] == "*")) length--;
            texts = texts.Take(length).ToArray();
            // The number that each date or time of a worksheet holds, as Excel stores it (Grid/analysis-source.mjs columnValues). Where
            // numbers are read it is that number, as on Windows: a day of 1900 or 1904 onwards, or a part of a day.
            var serials = col.TryGetProperty("serials", out var held) && held.ValueKind == JsonValueKind.Array && held.GetArrayLength() >= length
                ? held.EnumerateArray().Take(length).Select(v => v.ValueKind == JsonValueKind.Number ? v.GetDouble() : (double?)null).ToArray() : new double?[length];
            bool missing(string s) => s == "" || s == "*" || acceptMissingMarkers && (s == "."
                || s.Equals("MISSING", StringComparison.OrdinalIgnoreCase)
                || s.Equals(Formatting.MISSINGLABEL, StringComparison.OrdinalIgnoreCase)
                || s.Equals("NA", StringComparison.OrdinalIgnoreCase)
                || s.Equals("N/A", StringComparison.OrdinalIgnoreCase)
                || s.Equals("NaN", StringComparison.OrdinalIgnoreCase)
                || s.Equals("NULL", StringComparison.OrdinalIgnoreCase));
            bool numeric(string s) => missing(s) || double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n);
            bool coded = mode == DataAcquisitionMode.NumericCodingTextToCategories || mode == DataAcquisitionMode.NumericCodingTextToDummies;
            if (mode == DataAcquisitionMode.DateReplaceMissing) {
                bool date1904 = col.TryGetProperty("date1904", out var epoch) && epoch.ValueKind == JsonValueKind.True;
                AddVariable(new DateVariable(texts.Select((s, row) => {
                    if (serials[row] is double held) return DayOf(held, date1904);
                    if (missing(s)) return DateTime.MinValue;
                    if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return DayOf(number, date1904);
                    var read = ReadDate(s);
                    return read != DateTime.MinValue ? read : throw new ArgumentException($"{title}, row {row + 1}: ‘{s}’ is neither a date nor a time. Correct it or use * for a missing value.");
                }).ToArray(), title)); continue;
            }
            if (mode == DataAcquisitionMode.Text && host?.MovesCells != true) texts = Named(col, texts);
            if (mode == DataAcquisitionMode.Text || mode == DataAcquisitionMode.TextWithFormulae || mode == DataAcquisitionMode.TextNoTitles) { AddVariable(new StringVariable(texts, title)); continue; }
            if (mode == DataAcquisitionMode.CategoryReplaceMissing || mode == DataAcquisitionMode.CategoryCombineAllColumns || mode == DataAcquisitionMode.GroupIdentifiers || coded && texts.Where((s, row) => CanCode(row) && serials[row] == null).Any(s => !numeric(s))) {
                // Windows's mixed acquisition mode is internal: transformed categorical inputs are snapshots, never numeric pointers.
                if (alignedMixed) sourceEquivalent = directOrigins = false;
                texts = Named(col, texts);
                if (mode == DataAcquisitionMode.CategoryReplaceMissing) {
                    // A separately selected range can be shorter than the others, and then ends at its own last row.
                    int count = sliceOrigins == null ? categoryLength : Math.Min(categoryLength, length);
                    texts = Enumerable.Range(0, count).Select(r => r >= texts.Length || missing(texts[r]) ? Formatting.MISSINGLABEL : texts[r]).ToArray();
                    length = texts.Length;
                }
                if(mode==DataAcquisitionMode.GroupIdentifiers) {texts=texts.Where(s=>!missing(s)).ToArray();length=texts.Length;}
                var groups = new Dictionary<string, Group>();
                var cv = new ClassifierVariable { Title = title, Data = Enumerable.Repeat(Constant.MISSING, length).ToArray() };
                for (int r = 0; r < length; r++) {
                    string text = texts[r]; if (!CanCode(r) || missing(text)) continue;
                    if (!groups.TryGetValue(text, out var group)) { group = new Group(text, groups.Count); groups.Add(text, group); }
                    bool missingLabel = alignedMixed ? text.Equals(Formatting.MISSINGLABEL, StringComparison.OrdinalIgnoreCase) : text.Contains(Formatting.MISSINGLABEL);
                    group.NBin++; cv.Data[r] = missingLabel ? Constant.MISSING : group.Id;
                }
                cv.Groups = groups.Values.ToList();
                if (mode == DataAcquisitionMode.NumericCodingTextToDummies) {
                    var dummy = reread ? null : StatsDirect.Builtins.Sheet.ToDummyVariables(host, cv, true);
                    if (dummy == null) AddVariable(cv); else { directOrigins = false; foreach (var v in dummy.Variables) frame.Variables.Add(v); }
                } else AddVariable(cv);
                continue;
            }
            // Excel imports dates as ISO text. A control chart's sequence axis accepts
            // those dates on the same OLE date scale used by the Windows worksheet.
            // Keep other text strict; ambiguous locale-dependent dates are refused.
            double number(string s, int row) {
                if (missing(s)) return Constant.MISSING;
                if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n)) return n;
                if (sequenceDates && DateTime.TryParseExact(s, new[] { "yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd HH:mm:ss.FFFFFFF", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && date.Year >= 100)
                    return date.ToOADate();
                if (serials[row] is double serial) return serial;
                if (!CanCode(row)) {
                    // Keep a snapshot when text in an excluded row has no numeric worksheet equivalent.
                    sourceEquivalent = directOrigins = false;
                    return Constant.MISSING;
                }
                // A search for numbers passes over text, as on Windows: no number matches it, and it stays where it is.
                if (host?.Searching == true) return Constant.MISSING;
                throw new ArgumentException($"{title}, row {row + 1}: ‘{s}’ is not numeric. Correct it or use * for a missing value.");
            }
            double[] data = texts.Select(number).ToArray();
            if (mode == DataAcquisitionMode.NumericSkipMissing) data = data.Where(n => n != Constant.MISSING).ToArray();
            var observed = alignedMixed ? data.Where((n,row)=>CanCode(row) && n!=Constant.MISSING).ToArray() : data;
            if(mode==DataAcquisitionMode.NumericCodingTextToDummies && observed.All(n=>n>=int.MinValue && n<=int.MaxValue && n==Math.Truncate(n))) {
                var categories=observed.Distinct().ToArray();
                if(categories.Length>2 && categories.Length<Math.Min(observed.Length,12)) {
                    var classifier=new ClassifierVariable {Title=title,Data=data.Select((n,row)=>!CanCode(row) || alignedMixed && n==Constant.MISSING?Constant.MISSING:(double)Array.IndexOf(categories,n)).ToArray(),Groups=categories.Select((n,i)=>new Group(RoundTripNumber.Text(n),i){NBin=observed.Count(v=>v==n)}).ToList()};
                    var dummy=reread?null:StatsDirect.Builtins.Sheet.ToDummyVariables(host,classifier,true);
                    if(dummy!=null){directOrigins=false;foreach(var v in dummy.Variables)frame.Variables.Add(v);continue;}
                }
            }
            AddVariable(new DoubleVariable(data, title));
        }
        if (directOrigins && sliceOrigins == null) AttachOrigins(input, frame, originMode);
        // A saved column can legitimately have only missing values. Replay checks its exact hash before retaining it.
        if (frame.MaxRows == 0 && !(reread && (endAtData || mode == DataAcquisitionMode.CategoryReplaceMissing)))
            throw new ArgumentException("Enter at least one observation.");
        return frame;
    }
    // Where a frame's columns came from, for the engine's record of the run (RunRecord, shared with Windows): the form's
    // worksheet answer names the workbook, the sheet and the 0-based columns and 1-based rows it read (its "worksheet" and
    // "range" blocks), and the Swift host adds the workbook's path when the document is saved. Each variable then gets the
    // WorksheetOrigin the Windows grid would give it, and RunRecord writes the frame as pointers (file, sheet, column, rows,
    // hash) instead of values, with the first such frame as the record's source. The Mac grid's titles are its header row:
    // when the data start directly under it (firstRow 2 with hasTitle) the origin is rows [1, last] with the title row
    // counted in, as Windows records a selection that included its title row; otherwise the rows as selected, untitled.
    // An unsaved workbook has no path: its name is the path, so the record names the file and says it is unsaved. Nothing
    // attaches, and the frame is recorded as entered with its values, when the answer has no worksheet block or no workbook
    // name, when the columns do not map one to one onto the variables (dummy coding expanded a column, or every column was
    // combined into one), or when the ranges are not those of a worksheet. A long layout (groups by identifier) is pivoted
    // from a synthetic input without the block, so its groups are recorded as entered, as the Windows Gidx1/Gidx2 pivots
    // leave them without an origin; the raw cells stay in the history's "worksheet" block.
    internal static void AttachOrigins(JsonElement input, DataFrame frame, DataAcquisitionMode mode) {
        var origins = WorksheetOrigins(input, mode, frame.VariableCount);
        if (origins != null) for (int i = 0; i < frame.VariableCount; i++) frame.Variables[i].Origin = origins[i];
    }
    // A slice's bounds include its heading, when consumed. The separately supplied values begin at its first data row.
    static WorksheetOrigin[] SelectedSliceOrigins(JsonElement input, DataAcquisitionMode mode, IReadOnlyList<JsonElement> columns, JsonElement slices) {
        if (input.TryGetProperty("range", out _) || slices.ValueKind != JsonValueKind.Array || slices.GetArrayLength() != columns.Count)
            throw new ArgumentException("Choose one worksheet slice for each selected column.");
        if (!input.TryGetProperty("worksheet", out var worksheet) || worksheet.ValueKind != JsonValueKind.Object ||
            !OriginInteger(worksheet, "sheet", out int sheet) || sheet < 0)
            throw new ArgumentException("Choose the worksheet containing the selected rows.");
        string sheetName = OriginText(worksheet, "sheetName");
        string workbook = OriginText(worksheet, "workbookPath");
        if (string.IsNullOrEmpty(workbook)) workbook = OriginText(worksheet, "workbook");
        if (string.IsNullOrEmpty(sheetName) || string.IsNullOrEmpty(workbook))
            throw new ArgumentException("Choose the worksheet containing the selected rows.");
        if (mode == DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows) mode = DataAcquisitionMode.NumericPreserveRows;
        var origins = new WorksheetOrigin[slices.GetArrayLength()];
        for (int i = 0; i < origins.Length; i++) {
            var slice = slices[i];
            if (slice.ValueKind != JsonValueKind.Object || !OriginInteger(slice, "column", out int column) || column < 0 || column > 16383 ||
                !OriginInteger(slice, "firstRow", out int firstRow) || !OriginInteger(slice, "lastRow", out int lastRow) ||
                firstRow < 1 || lastRow < firstRow || lastRow > 1048576 || !slice.TryGetProperty("hasTitle", out var titled) ||
                titled.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new ArgumentException("Choose a valid range of worksheet rows for each selected column.");
            bool hasTitle = titled.GetBoolean();
            int rows = lastRow - firstRow + 1;
            var mapped = VisibleWorksheetRows.Read(slice, firstRow + (hasTitle ? 1 : 0), lastRow);
            int valuesCount = mapped?.Length ?? rows - (hasTitle ? 1 : 0);
            var data = columns[i];
            if (valuesCount < 1 || data.ValueKind != JsonValueKind.Object || OriginText(data, "title") == null ||
                !data.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Array || values.GetArrayLength() != valuesCount)
                throw new ArgumentException("The values must match the selected worksheet rows after any heading is removed.");
            int top = firstRow - 1;
            origins[i] = new WorksheetOrigin(workbook, sheetName, column, top, rows, mode, hasTitle, mapped != null, 0) {
                DataRowIndices = mapped,
                FirstDataRow = mode is DataAcquisitionMode.NumericReplaceMissing or DataAcquisitionMode.CategoryReplaceMissing ? top + (hasTitle ? 1 : 0) : -1
            };
        }
        return origins;
    }
    // The origin of each column of a worksheet answer whose columns map one to one onto that many variables, as above, or null.
    static WorksheetOrigin[] WorksheetOrigins(JsonElement input, DataAcquisitionMode mode, int variables) {
        if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty("worksheet", out var worksheet) || worksheet.ValueKind != JsonValueKind.Object) return null;
        string sheetName = OriginText(worksheet, "sheetName"); if (string.IsNullOrEmpty(sheetName)) return null;
        string workbook = OriginText(worksheet, "workbookPath"); if (string.IsNullOrEmpty(workbook)) workbook = OriginText(worksheet, "workbook"); if (string.IsNullOrEmpty(workbook)) return null;
        if (!input.TryGetProperty("range", out var range) || range.ValueKind != JsonValueKind.Object || !input.TryGetProperty("columns", out var columns) || columns.ValueKind != JsonValueKind.Array) return null;
        if (!range.TryGetProperty("columns", out var indices) || indices.ValueKind != JsonValueKind.Array || indices.GetArrayLength() != columns.GetArrayLength() || indices.GetArrayLength() != variables) return null;
        if (!OriginInteger(range, "firstRow", out int firstRow) || !OriginInteger(range, "lastRow", out int lastRow) || firstRow < 1 || lastRow < firstRow || lastRow > 1048576) return null;
        var columnIndices = new int[variables]; int i = 0;
        foreach (var index in indices.EnumerateArray()) { if (index.ValueKind != JsonValueKind.Number || !index.TryGetInt32(out int c) || c < 0 || c > 16383) return null; columnIndices[i++] = c; }
        bool hasTitle = worksheet.TryGetProperty("hasTitle", out var titled) && titled.ValueKind == JsonValueKind.True && firstRow == 2;
        int topRow = hasTitle ? 0 : firstRow - 1, rows = hasTitle ? lastRow : lastRow - firstRow + 1;
        // Windows 5.3.36 (CellColumnSelection.GetWorksheetOrigin), and 5.4.35 for categories: these readers take their values from consecutive
        // rows from the first data row, which places every value. On the Mac that row is the first row of the answer's range.
        int firstDataRow = mode is DataAcquisitionMode.NumericReplaceMissing or DataAcquisitionMode.Variant or DataAcquisitionMode.CategoryReplaceMissing ? firstRow - 1 : -1;
        var mapped = VisibleWorksheetRows.Read(range,firstRow,lastRow);
        if (mapped != null && columns.EnumerateArray().Any(c => c.GetProperty("values").GetArrayLength() != mapped.Length))
            throw new ArgumentException("The visible worksheet rows do not match the selected data.");
        return columnIndices.Select(c => new WorksheetOrigin(workbook, sheetName, c, topRow, rows, mode, hasTitle, mapped != null, 0)
            { FirstDataRow = firstDataRow, DataRowIndices = mapped }).ToArray();
    }
    static string OriginText(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    static bool OriginInteger(JsonElement element, string name, out int value) { value = 0; return element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out value); }
    internal static bool IsLongLayout(JsonElement input) => input.ValueKind == JsonValueKind.Object && input.TryGetProperty("layout", out var layout) && layout.ValueKind == JsonValueKind.String && layout.GetString() == "long";
    // Raw ranges for a pivot are positional. ID columns form a composite key; missing key
    // components are handled by Classify. Each data, block or outcome selection must supply
    // exactly that many observations, regardless of its physical starting row.
    internal static JsonElement ValidateGroupedRanges(JsonElement input, bool block, bool outcomes) {
        if (!input.TryGetProperty("slices", out var slices)) return input;
        const string invalid = "Choose a worksheet range for each group identifier and data role.";
        if (slices.ValueKind != JsonValueKind.Array || !input.TryGetProperty("columns", out var data) ||
            data.ValueKind != JsonValueKind.Array || data.GetArrayLength() != 1 ||
            !input.TryGetProperty("groupIdentifiers", out var ids) || ids.ValueKind != JsonValueKind.Array || ids.GetArrayLength() == 0)
            throw new ArgumentException(invalid);
        var raw = new List<JsonElement> { data[0] };
        var roles = new List<string> { "data" };
        void Append(JsonElement columns, string role) {
            foreach (var column in columns.EnumerateArray()) { raw.Add(column); roles.Add(role); }
        }
        Append(ids, "id");
        void Optional(string key, string role, bool required) {
            if (!input.TryGetProperty(key, out var columns)) { if (required) throw new ArgumentException(invalid); return; }
            if (!required || columns.ValueKind != JsonValueKind.Array || columns.GetArrayLength() == 0) throw new ArgumentException(invalid);
            Append(columns, role);
        }
        Optional("blockIdentifiers","block",block);
        Optional("outcomeColumns","outcome",outcomes);
        if (slices.GetArrayLength() != raw.Count) throw new ArgumentException(invalid);
        SelectedSliceOrigins(input, DataAcquisitionMode.NumericPreserveRows, raw, slices);
        int requiredRows = ids.EnumerateArray().Max(c => c.GetProperty("values").GetArrayLength());
        for (int i = 0; i < raw.Count; i++) {
            var s = slices[i];
            if (OriginText(s,"role") != roles[i] || !OriginInteger(s,"sheetIndex",out int sheet) || sheet < 0 ||
                string.IsNullOrEmpty(OriginText(s,"sheetName")))
                throw new ArgumentException(invalid);
        }
        // Composite IDs are still one selection whose length is the longest ID column.
        // A shorter component remains subject to the existing per-row identifier checks.
        int common = requiredRows;
        for (int i = 0; i < raw.Count; i++)
            if (roles[i] != "id") common = Math.Min(common, raw[i].GetProperty("values").GetArrayLength());
        for (int i = 0; i < raw.Count; i++) {
            if (roles[i] != "id" && raw[i].GetProperty("values").GetArrayLength() != requiredRows) {
                if (raw.All(c => EmptyAfter(c.GetProperty("values"), common))) return TrimWorksheetData(input, common);
                // The columns of one role are one selection on Windows, so the refusal gives the rows of them all.
                var counts = raw.Where((_, other) => roles[other] == roles[i]).Select(c => c.GetProperty("values").GetArrayLength()).ToArray();
                throw new ArgumentException(RowCountMessage(requiredRows, counts.Min(), counts.Max()));
            }
        }
        return input;
    }
    // The answer's provenance kept with a record the host builds itself (a pivoted long layout, a two-dimensional or a
    // covariance frame): where the columns came from (source, range and the worksheet pointers the form sends), how they
    // were laid out (layout, roles) and that trailing blank cells were kept (preserveRows). The engine reads none of these.
    internal static void CopyProvenance(JsonElement input, Dictionary<string, object> record) {
        if (input.ValueKind != JsonValueKind.Object) return;
        foreach (var property in input.EnumerateObject()) if (property.Name is "source" or "range" or "slices" or "preserveRows" or "layout" or "roles" or "worksheet") record[property.Name] = property.Value.Clone();
    }
    // The kind the run record names for an input the form described by its control: a 2 by 2 table is asked as a grid,
    // a date as text and picks as select lists (the Windows RunRecord.KindOf names).
    internal static string RecordKind(Parameter p, string kind) => p switch { Double2By2Parameter => "table", DateParameter => "date", PickVariablesParameter => "variables", PickFromListParameter => "choice", _ => kind };
    // What the history records for an input: the answer as given; for a 2 by 2 table also the labels of its rows and
    // columns; for long data the pivoted variables, so the report's inputs, the R script and an instant rerun see exactly
    // what the engine analysed, with the answer's provenance (source, rows, worksheet pointers, which columns identified the groups).
    internal static object Recorded(Parameter p, JsonElement input, ParameterBag filled) {
        if (p is Double2By2Parameter t && input.ValueKind == JsonValueKind.Object) {
            // As the Windows run notes a table typed in: a missing prompt is an empty label.
            var table = new Dictionary<string, object>();
            foreach (var property in input.EnumerateObject()) table[property.Name] = property.Value.Clone();
            table["rowLabels"] = new[] { t.TopRowPrompt ?? "", t.BottomRowPrompt ?? "" };
            table["columnLabels"] = new[] { t.LeftColumnPrompt ?? "", t.RightColumnPrompt ?? "" };
            // What the rows and the columns stand for (e.g. Outcome and Characteristic): the dimnames of the matrix an R script builds.
            table["rowsTitle"] = t.RowsPrompt ?? ""; table["columnsTitle"] = t.ColumnsPrompt ?? "";
            return table;
        }
        if (!(p is FrameParameter) || !IsLongLayout(input) || !filled.ContainsKey(p.Name)) return input;
        var record = new Dictionary<string, object>();
        CopyProvenance(input, record);
        record["identifiers"] = IdentifierColumns(input, "groupIdentifiers").Select(c => c.title).ToArray();
        var blocks = IdentifierColumns(input, "blockIdentifiers"); if (blocks.Length > 0) record["blocks"] = blocks.Select(c => c.title).ToArray();
        record["columns"] = ((dynamic)FrameInput(filled[p.Name].AsDataFrame)).columns;
        return record;
    }
    // Groups by identifier, as the Windows shell's Gidx1 (one identifier) and Gidx2 (treatment and
    // block identifiers) build them: groups in order of first appearance, labelled by the identifier
    // text (several identifier columns joined with ", "), one variable per group titled
    // data_identifiers_label, missing data kept unless the frame skips missing values.
    internal static DataFrame PivotLongFrame(JsonElement input, FrameParameter f, ITemplateProcessor processor, ParameterBag context, OperationHost host) {
        if (!f.ShouldAskForGroupId || !(f.DataAcquisitionMode is DataAcquisitionMode.NumericReplaceMissing or DataAcquisitionMode.NumericSkipMissing)) throw new ArgumentException("This step takes each group in its own column.");
        input = ValidateGroupedRanges(input, f.GroupIdentifierMode == GroupIdentifierMode.TreatmentAndBlock, false);
        int min = f.MinimumColumns(processor, context), max = f.MaximumColumns(processor, context);
        if (!input.TryGetProperty("columns", out var columns) || columns.ValueKind != JsonValueKind.Array || columns.GetArrayLength() != 1) throw new ArgumentException("Choose one data column for groups by identifier.");
        string source = input.TryGetProperty("source", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : "Worksheet";
        var dataFrame = ReadFrame(JsonSerializer.SerializeToElement(new { source, preserveRows = true, columns = new[] { columns[0] } }), DataAcquisitionMode.NumericReplaceMissing, host);
        var dataVariable = (DoubleVariable)dataFrame.Variables[0];
        var identifiers = IdentifierColumns(input, "groupIdentifiers");
        bool twoWay = f.GroupIdentifierMode == GroupIdentifierMode.TreatmentAndBlock;
        if (identifiers.Length == 0) throw new ArgumentException(twoWay ? "Choose a treatment (column) identifier column." : "Choose at least one group identifier column.");
        if (identifiers.Length > (twoWay ? 1 : 20)) throw new ArgumentException(twoWay ? "Choose one treatment identifier column." : "Choose up to 20 group identifier columns.");
        int rows = Math.Max(dataVariable.Length, identifiers.Max(c => c.values.Length));
        string groupTitle = string.Join(", ", identifiers.Select(c => c.title));
        var groupIds = Classify(identifiers, rows, dataVariable, "group", out var groups);
        if (!twoWay) {
            if (groups.Count < min || groups.Count > max) throw new ArgumentException(CountMessage(min, max, groups.Count));
            bool skipMissing = f.DataAcquisitionMode == DataAcquisitionMode.NumericSkipMissing;
            var output = new DataFrame { Name = dataFrame.Name };
            for (int i = 0; i < groups.Count; i++) {
                var values = new List<double>();
                for (int j = 0; j < rows; j++) {
                    if (groupIds[j] != i) continue;
                    double x = j < dataVariable.Length ? dataVariable.Data[j] : Constant.MISSING;
                    if (skipMissing && x == Constant.MISSING) continue;
                    values.Add(x);
                }
                // Whether or not the method leaves missing values out, as Windows' BuildGroupsByIdentifier.
                if (values.All(x => x == Constant.MISSING)) throw new ArgumentException(HostComplexData.NoNumbers(groups[i]));
                output.Variables.Add(new DoubleVariable(values.ToArray(), groups.Count > 1 ? dataVariable.Title + "_" + groupTitle + "_" + groups[i] : dataVariable.Title));
            }
            return output;
        }
        var blocks = IdentifierColumns(input, "blockIdentifiers");
        if (blocks.Length != 1) throw new ArgumentException("Choose one block (row) identifier column.");
        if (groups.Count < min || groups.Count > max) throw new ArgumentException(CountMessage(min, max, groups.Count));
        var sizes = new int[groups.Count]; for (int j = 0; j < rows; j++) if (groupIds[j] >= 0) sizes[groupIds[j]]++;
        if (sizes.Any(n => n != sizes[0])) throw new ArgumentException("All groups must be the same size: each treatment needs one observation in every block.");
        var blockIds = Classify(blocks, rows, dataVariable, "block", out var blockLabels);
        var blockSizes = new int[blockLabels.Count]; for (int j = 0; j < rows; j++) if (blockIds[j] >= 0) blockSizes[blockIds[j]]++;
        int blockMax = blockSizes.DefaultIfEmpty(0).Max();
        if (blockMax > groups.Count) throw new ArgumentException($"Two way ANOVA requires only one observation per block - you entered {(blockMax / (double)groups.Count).ToString(CultureInfo.InvariantCulture)}. Please use a repeated/replicate measures method for repeated observations.");
        int perTreatment = sizes.DefaultIfEmpty(0).Max();
        if (blockLabels.Count > perTreatment) throw new ArgumentException("Each block must have one observation for every treatment.");
        var result = new DataFrame { Name = dataFrame.Name };
        for (int i = 0; i < groups.Count; i++) {
            var data = Enumerable.Repeat(Constant.MISSING, perTreatment).ToArray();
            var occupied = new bool[perTreatment];
            for (int j = 0; j < rows; j++) {
                if (groupIds[j] != i) continue;
                if (blockIds[j] < 0) throw new ArgumentException($"Row {j + 1} of the data selected has no block identifier.");
                // Equal marginal counts do not establish one observation per treatment/block.
                // Reject duplicates (including explicit missing values) before any value is overwritten.
                if (occupied[blockIds[j]]) throw new ArgumentException($"Treatment '{groups[i]}' has more than one observation in block '{blockLabels[blockIds[j]]}'. Use a repeated/replicate measures method for repeated observations.");
                occupied[blockIds[j]] = true;
                data[blockIds[j]] = j < dataVariable.Length ? dataVariable.Data[j] : Constant.MISSING;
            }
            result.Variables.Add(new DoubleVariable(data, groups.Count > 1 ? dataVariable.Title + "_" + groupTitle + "_" + groups[i] : dataVariable.Title));
        }
        return result;
    }
    internal static (string title, string[] values)[] IdentifierColumns(JsonElement input, string name) {
        if (!input.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return Array.Empty<(string, string[])>();
        return list.EnumerateArray().Select((c, i) => (
            c.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : "Column " + (i + 1),
            c.TryGetProperty("values", out var v) && v.ValueKind == JsonValueKind.Array ? Named(c, v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Null ? "" : x.ToString().Trim()).ToArray()) : Array.Empty<string>())).ToArray();
    }
    // The cells of a column as the names of groups, categories and labels. A number is named as the worksheet shows it, as on Windows: 1.5 also
    // where 1.50 was typed, and 3 where a formula gave 2.9999999999999996. The page marks a column that holds such numbers with `textRows`
    // (Grid/analysis-source.mjs, columnValues): the places of the texts that only look like a number, such as 01. They stay as they are.
    static string[] Named(JsonElement column, string[] texts) {
        if (!column.TryGetProperty("textRows", out var list) || list.ValueKind != JsonValueKind.Array) return texts;
        var words = list.EnumerateArray().Select(row => row.GetInt32()).ToHashSet();
        return texts.Select((text, row) => words.Contains(row) ? text : NumberName(text)).ToArray();
    }
    // A number of up to 15 figures, as numbers are typed, keeps them all. One with more was worked out: without the rounding in its last
    // figures it is a decimal again or, where 15 figures do not end it, such as a third, it has the figures of a wide cell (Grid/number-format.mjs).
    static string NumberName(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && double.IsFinite(x) ? WorkbookIO.JsNumber(ShownNumber(x)) : text;
    internal static double ShownNumber(double x) {
        double size = Math.Abs(x), rounded = FirstFigures(size);
        if (rounded != size && size.ToString("E14", CultureInfo.InvariantCulture) is var held && held[held.IndexOf('E') - 1] != '0')
            rounded = Read(size.ToString(size >= 1E11 || size < 1E-4 ? "E5" : size >= 1E10 ? "E10" : size >= 1 ? "E9" : "F9", CultureInfo.InvariantCulture));
        return Math.CopySign(rounded, x);
    }
    // A number with its first 15 figures, all that Excel has of one. A whole number keeps them all.
    internal static double FirstFigures(double x) => Math.Abs(x) >= 1E15 || x == Math.Truncate(x) ? x : Read(x.ToString("E14", CultureInfo.InvariantCulture));
    static double Read(string text) => double.Parse(text, CultureInfo.InvariantCulture);
    // Group index per row (-1 where the row has no identifier), labels in order of first appearance.
    internal static int[] Classify((string title, string[] values)[] identifiers, int rows, DoubleVariable data, string what, out List<string> labels, string dataName = null) {
        var ids = new int[rows]; var index = new Dictionary<string, int>(); labels = new List<string>();
        for (int r = 0; r < rows; r++) {
            var parts = identifiers.Select(c => r < c.values.Length ? c.values[r] : "").ToArray();
            bool blank = parts.Any(t => t == "" || t == "*");
            bool hasData = r < data.Length && data.Data[r] != Constant.MISSING;
            if (blank) {
                if (hasData) throw new ArgumentException($"Row {r + 1} of the {(dataName == null ? "" : dataName + " ")}data selected has a value but no {what} identifier. Give every data row an identifier or leave the cell blank.");
                ids[r] = -1; continue;
            }
            string label = string.Join(", ", parts);
            if (!index.TryGetValue(label, out int id)) { id = labels.Count; index[label] = id; labels.Add(label); }
            ids[r] = id;
        }
        return ids;
    }
    internal static string CountMessage(int min, int max, int count) =>
        min == max ? $"The identifiers define {count} group{(count == 1 ? "" : "s")}; this method needs exactly {min}."
        : count < min ? $"The identifiers define {count} group{(count == 1 ? "" : "s")}; this method needs at least {min}."
        : $"The identifiers define {count} groups; this method takes at most {max}.";
    // A missing number is written as "*", as the forms and the R script generator expect.
    internal static object FrameInput(DataFrame frame) => new {columns=frame.Variables.Select(v=>new {title=v.Title,values=Enumerable.Range(0,v.Length).Select(r=>{var x=v.DataAsObject(r);return x is double d&&(d==Constant.MISSING||!double.IsFinite(d))?"*":x;}).ToArray()}).ToArray()};
    static readonly string[] DateForms = { "yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.FFFFFFF", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ss.FFFFFFF" };
    static readonly string[] ClockForms = { @"hh\:mm", @"hh\:mm\:ss", @"hh\:mm\:ss\.FFFFFFF" };
    // A date, a time or both. The worksheet and the form write them as 2026-03-01 and 10:00:00, which are read alike in every region; anything
    // else is read as Windows reads it, with day and month in the order of the region. A time alone is on Parsing.NoDate, as a time in the
    // worksheet is. DateTime.MinValue where the text is neither.
    static DateTime ReadDate(string text) =>
        DateTime.TryParseExact(text, DateForms, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date
        : TimeSpan.TryParseExact(text, ClockForms, CultureInfo.InvariantCulture, out var clock) ? Parsing.NoDate + clock : Parsing.Cdate_Txt(text);
    // And how the form shows one: without a midnight that nobody typed.
    static string DateEntry(DateTime date) =>
        date.ToString(date.Date == Parsing.NoDate ? "HH:mm:ss" : date.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    // The day and time that a number of the worksheet stands for, as Windows reads it (frmSpreadsheetGear.cs GetCellDateValues, which is not
    // compiled here). Below 1 it is a time alone. A workbook that counts from 1904 is 1462 days behind, and Excel's own 29 February 1900 puts
    // the days before it one behind. DateTime.MinValue, a missing value, for a number that is no day.
    static DateTime DayOf(double number, bool date1904) {
        if (date1904 && number >= 1) number += 1462;
        return number is >= 0 and < 2958466 ? DateTime.FromOADate(number is >= 1 and < 60 ? number + 1 : number) : DateTime.MinValue;
    }
    internal static object ScalarOutputs(ParameterBag bag) => bag.Where(p => p.Value != null && p.Value.Direction == FilledParameterDirection.Output && (p.Value.AsObject is string || p.Value.AsObject is bool || p.Value.AsObject is int || p.Value.AsObject is double d && double.IsFinite(d))).ToDictionary(p => p.Key, p => p.Value.AsObject);
    internal static object FrameOutput(DataFrame frame, bool formulae) => FrameOutput(frame, formulae, null, false, null, false);
    // An output frame for the grid: cells (missing values left out), each variable's length, and how the
    // Windows shell would place it in the worksheet (placement, keepSelection, missingIndicator, formulae).
    // `byRows`: the values belong to the rows of a worksheet selection, so that the page can put them beside these (write-back.mjs).
    internal static object FrameOutput(DataFrame frame, bool formulae, string placement, bool keepSelection, string missingIndicator, bool byRows, bool categoryKey = false) {
        var cells = new List<object>();
        for (int c = 0; c < frame.VariableCount; c++) {
            // A variable without a title (a rotated block) gets no title cell, as Windows writes none; a null
            // entry of a text variable is a blank cell, not a missing value.
            var v = frame.Variables[c]; if (v.Title != null) cells.Add(new { col = c, row = 0, text = v.Title, kind = "text" });
            for (int r = 0; r < v.Length; r++) { object o = v.DataAsObject(r); if (o is double missing && (missing == Constant.MISSING || !double.IsFinite(missing))) continue; if (o == null) { cells.Add(new { col = c, row = r + 1, text = "", kind = "text" }); continue; } cells.Add(new { col = c, row = r + 1, text = RoundTripNumber.ObjectText(o, CultureInfo.InvariantCulture), kind = o is double || o is int ? "number" : "text" }); }
        }
        return new { name = frame.Name ?? "Analysis data", rows = frame.MaxRows + 1, columns = frame.VariableCount, cells, headerRow = true, hidden = false, lengths = frame.Variables.Select(v => v.Length).ToArray(), byRows, categoryKey, placement, keepSelection, missingIndicator, formulae, searched = Searched(frame) };
    }
    // The columns that a search of worksheet cells gives (StatsDirectUI/Data/SearchedCells.cs) take the place of the cells that matched and of
    // no others, as on Windows (write-back.mjs planSearched): for each column where the values that were read stand in the worksheet, and which
    // of them matched. Null for other results, and for values that were typed in the form.
    static object Searched(DataFrame frame) {
        if (frame is not SearchedCells found || found.Matched.Count != found.VariableCount || found.Variables.Any(v => v.Origin is not WorksheetOrigin { TopRow: >= 0 })) return null;
        return new {
            deletes = found.Deletes, deletesRows = found.DeletesRows,
            columns = found.Variables.Select((v, c) => {
                var origin = (WorksheetOrigin)v.Origin;
                return new { column = origin.Column, firstRow = origin.TopRow + (origin.HasTitle ? 1 : 0), lastRow = origin.TopRow + origin.Rows - 1, rows = origin.DataRowIndices, count = found.Matched[c].Length,
                    matched = Enumerable.Range(0, found.Matched[c].Length).Where(r => found.Matched[c][r]).ToArray() };
            }).ToArray()
        };
    }
}
