// Checks the Mac descriptor contract against the Windows InlineParameterPreparer
// semantics for every XML parameter, including parameters inside conditional steps.
// This is a descriptor audit with controlled contexts, not a numerical branch replay.
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.TemplateProcessing;
using StatsDirect.UI;
using StatsDirect.Utilities;

_ = SdApplication.SoleInstance;
var engine = typeof(Parameter).Assembly;
var host = (ITemplateHost)Activator.CreateInstance(engine.GetType("StatsDirect.UI.ViewerHost")!, new object[]{new List<OperationTestInputParameter>()})!;
ITemplateProcessor processor = new TemplateProcessor(host);
var describe = engine.GetType("HostParameters")!.GetMethod("Describe", BindingFlags.NonPublic|BindingFlags.Static)!;
var parse = engine.GetType("HostParameters")!.GetMethod("Parse", BindingFlags.NonPublic|BindingFlags.Static)!;
var results = new List<object>(); var failures = new List<string>(); int checkedCount=0, routed=0;
var controls=new Dictionary<string,JsonElement>();
var worksheetContracts = new List<(string route, DataAcquisitionMode mode)>();
var predecessorCases = new List<string>();
var acquisitionCases = new List<string>();
var boundaryCases = new List<string>();
var pastDataCases = new List<(string id, DataAcquisitionMode mode, string outcome)>();
void Control(JsonElement descriptor) {
    string kind=descriptor.GetProperty("kind").GetString();
    if(kind=="grid")return; // Real Cuzick and stratified grids are covered by the native engine test.
    string key=kind=="selectList"?kind+":"+descriptor.GetProperty("multiple")+":"+descriptor.GetProperty("allowNone"):kind;
    if(!controls.ContainsKey(key))controls[key]=descriptor.Clone();
}
JsonElement Describe(Parameter p, ParameterBag context) => JsonSerializer.SerializeToElement(describe.Invoke(null,new object[]{p,processor,context,host.Preferences,null}));
ParameterBag Parse(Parameter p, object value, ParameterBag context) => (ParameterBag)parse.Invoke(null,new object[]{p,JsonSerializer.SerializeToElement(value),processor,context,null})!;
void Equal(object actual, object expected, string field) {
    if(JsonSerializer.Serialize(actual)!=JsonSerializer.Serialize(expected)) throw new Exception(field+": expected "+JsonSerializer.Serialize(expected)+", got "+JsonSerializer.Serialize(actual));
}
JsonElement? Optional(JsonElement descriptor, string field) => descriptor.TryGetProperty(field, out var value) ? value : null;
void Refuses(Parameter parameter, object answer, ParameterBag context, string message) {
    try { Parse(parameter, answer, context); }
    catch (TargetInvocationException error) when (error.InnerException is ArgumentException argument && argument.Message == message) { return; }
    throw new Exception("Expected the worksheet answer to be refused: " + message);
}
bool SupportsSliceMode(DataAcquisitionMode mode, bool embedded) => mode switch {
    DataAcquisitionMode.NumericSkipMissing or DataAcquisitionMode.NumericReplaceMissing or DataAcquisitionMode.CategoryReplaceMissing or
    DataAcquisitionMode.Text or DataAcquisitionMode.DateReplaceMissing or DataAcquisitionMode.NumericPreserveRows or
    DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows or DataAcquisitionMode.CategoryCombineAllColumns => true,
    DataAcquisitionMode.GroupIdentifiers or DataAcquisitionMode.TextWithFormulae or
    DataAcquisitionMode.TextNoTitles or DataAcquisitionMode.NumericCodingTextToCategories or DataAcquisitionMode.NumericCodingTextToDummies or
    DataAcquisitionMode.Variant => false,
    DataAcquisitionMode.NotSet when embedded => false,
    _ => throw new Exception("Review the worksheet route for acquisition mode " + mode)
};
// Windows's words (GridSelectionProcessor.GetCellEqual) for a selection without the number of rows an earlier input fixed.
string RowCounts(int required, int fewest, int? most = null) =>
    $"Error: each selected column must provide {required} data rows. This selection provides {(most == null ? $"{fewest} rows" : $"{fewest} to {most} rows per column")}."
    + "\r\n\r\nSelect matching row ranges, checking their first and last rows and any blank or hidden rows.";
// The modes whose worksheet columns Windows ends where their data end (CellArrayProcessor.ProcessCellArray), and those that keep every
// selected row for other selections to be placed beside them. NumericSkipMissing leaves out every missing value.
bool EndsAtData(DataAcquisitionMode mode) => mode is DataAcquisitionMode.NumericReplaceMissing or DataAcquisitionMode.Text or
    DataAcquisitionMode.CategoryReplaceMissing or DataAcquisitionMode.DateReplaceMissing or DataAcquisitionMode.TextWithFormulae or
    DataAcquisitionMode.TextNoTitles or DataAcquisitionMode.NumericCodingTextToCategories or DataAcquisitionMode.NumericCodingTextToDummies or
    DataAcquisitionMode.Variant;
bool KeepsRows(DataAcquisitionMode mode) => mode is DataAcquisitionMode.NumericPreserveRows or
    DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows or DataAcquisitionMode.CategoryCombineAllColumns;
const string fixtureBook = "/fixtures/Catalogue.xlsx";
const string fixtureSheet = "Measurements";
var fixtureWorksheet = new { workbook = "Display name.xlsx", workbookPath = fixtureBook, sheetName = fixtureSheet, sheet = 2, hasTitle = true };

WorksheetColumn FixtureColumn(DataAcquisitionMode mode, int i, int rows, int dataFirstRow, bool hasTitle, bool separate) {
    bool skipMissing = mode == DataAcquisitionMode.NumericSkipMissing;
    int sourceRows = skipMissing ? rows + 2 : rows;
    string[] values = Enumerable.Range(0, sourceRows).Select(r => mode switch {
        DataAcquisitionMode.DateReplaceMissing => new DateTime(2026, 1, 1).AddDays(r + i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DataAcquisitionMode.Text when r == 0 => i % 2 == 0 ? "008" : "2026-01-03",
        DataAcquisitionMode.Text or DataAcquisitionMode.CategoryReplaceMissing or DataAcquisitionMode.CategoryCombineAllColumns => $"Level {i + 1}.{r + 1}",
        _ => $"{10 * (i + 1) + r}.25"
    }).ToArray();
    if (rows > 2 || skipMissing) values[1] = "*";
    // Categories end at the last one in any column, or at a column's own last row where that comes first.
    if (skipMissing || separate && mode == DataAcquisitionMode.CategoryReplaceMissing) values[^1] = "";
    return new WorksheetColumn($"Column fixture {i + 1}", values,
        separate ? (i % 2 == 0 ? 7 : 2) : 30 - i,
        dataFirstRow, hasTitle);
}
object SliceAnswer(WorksheetColumn[] columns) => new {
    source = fixtureSheet, worksheet = fixtureWorksheet,
    columns = columns.Select(column => new { title = column.Title, values = column.Values }),
    slices = columns.Select(column => new { column = column.Column, firstRow = column.FirstRow, lastRow = column.LastRow, hasTitle = column.HasTitle })
};
object RectangleAnswer(WorksheetColumn[] columns) => new {
    source = fixtureSheet, worksheet = fixtureWorksheet, preserveRows = true,
    columns = columns.Select(column => new { title = column.Title, values = column.Values }),
    range = new { columns = columns.Select(column => column.Column), firstRow = columns[0].DataFirstRow, lastRow = columns[0].LastRow }
};
// blankRowsBelow: how many rows below the data the answer also selected.
void CheckAcquiredFrame(FrameParameter parameter, ParameterBag context, WorksheetColumn[] columns, object answer, int blankRowsBelow = 0) {
    var mode = parameter.SelectionMode;
    var acquired = Parse(parameter, answer, context)[parameter.Name].AsDataFrame;
    var expectedMode = mode == DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows ? DataAcquisitionMode.NumericPreserveRows : mode;
    Equal(acquired.Name, fixtureSheet, "acquired frame name");
    Equal(acquired.VariableCount, columns.Length, "acquired column count");
    for (int i = 0; i < columns.Length; i++) {
        var column = columns[i];
        var variable = acquired.Variables[i];
        if (variable.Origin is not WorksheetOrigin origin) throw new Exception($"No worksheet origin for acquired column {i + 1}.");
        Equal(variable.Title, column.Title, $"column {i + 1} acquired in selection order");
        Equal(new { origin.WorkbookPath, origin.WorksheetName, origin.Column, origin.TopRow, origin.Rows, origin.HasTitle, origin.Mode, origin.WasFiltered, origin.FirstDataRow },
            new { WorkbookPath = fixtureBook, WorksheetName = fixtureSheet, column.Column, TopRow = column.FirstRow - 1,
                Rows = column.Values.Length + blankRowsBelow + (column.HasTitle ? 1 : 0), column.HasTitle, Mode = expectedMode, WasFiltered = false,
                FirstDataRow = expectedMode is DataAcquisitionMode.NumericReplaceMissing or DataAcquisitionMode.CategoryReplaceMissing ? column.DataFirstRow - 1 : -1 }, $"column {i + 1} physical worksheet origin");
        if (mode == DataAcquisitionMode.Text) {
            Equal(((StringVariable)variable).Data, column.Values, "text values");
        } else if (mode == DataAcquisitionMode.CategoryReplaceMissing) {
            var categories = (ClassifierVariable)variable;
            int lastCategory = columns.Max(item => Array.FindLastIndex(item.Values, value => value != "" && value != "*") + 1);
            Equal(categories.Data.Select(code => code == Constant.MISSING ? "*" : categories.GroupWithId(code).Label).ToArray(),
                column.Values.Take(lastCategory).Select(value => value == "" ? "*" : value).ToArray(), "category values and missing positions");
        } else if (mode == DataAcquisitionMode.CategoryCombineAllColumns) {
            // The strata, matched sets, subjects or units of the rows: every selected row keeps its place.
            var categories = (ClassifierVariable)variable;
            Equal(categories.Data.Select(code => code == Constant.MISSING ? "*" : categories.GroupWithId(code).Label).ToArray(),
                column.Values.Select(value => value == "" ? "*" : value).Concat(Enumerable.Repeat("*", blankRowsBelow)).ToArray(), "category of each row and missing positions");
        } else if (mode == DataAcquisitionMode.DateReplaceMissing) {
            Equal(((DateVariable)variable).Data, column.Values.Select(value => value == "*" ? DateTime.MinValue :
                DateTime.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray(), "date values");
        } else {
            double[] numbers = column.Values.Select(value => value == "*" || value == "" ? Constant.MISSING :
                double.Parse(value, CultureInfo.InvariantCulture)).ToArray();
            if (KeepsRows(mode)) numbers = numbers.Concat(Enumerable.Repeat(Constant.MISSING, blankRowsBelow)).ToArray();
            if (mode == DataAcquisitionMode.NumericSkipMissing) numbers = numbers.Where(value => value != Constant.MISSING).ToArray();
            Equal(((DoubleVariable)variable).Data, numbers, "numeric values and missing positions");
        }
    }
}
WorksheetColumn[] RunPastData(WorksheetColumn[] columns, int blankRows) =>
    columns.Select(column => column with { Values = column.Values.Concat(Enumerable.Repeat("", blankRows)).ToArray() }).ToArray();
// Edit > Select All, a rectangle dragged past the data, or a last row typed below them: `columns` are the data, without those blank rows.
void CheckSelectionPastData(string id, FrameParameter frame, ParameterBag context, WorksheetColumn[] columns, int? resolvedRows) {
    const int beyond = 7;
    var mode = frame.SelectionMode;
    int rows = columns[0].Values.Length;
    var answer = RectangleAnswer(RunPastData(columns, beyond));
    // Windows GridSelectionProcessor.EndAfter: where the rows are fixed, by an earlier selection or by the last value of an input that takes
    // no missing one or ends with its data (Windows 5.4.35), empty cells below them are left out. A typed * or a value below them is not.
    bool endsWithData = frame.PreserveRowAlignment && (frame.EndsWithData || frame.Validators?.Any(validator => validator.ValidatorName == "NoMissingData") == true);
    // Predictors that may hold text follow the same rule (Tests/test_trailing_worksheet_rows.py), as on Windows from version 5.4.22.
    if (KeepsRows(mode) && (resolvedRows != null || endsWithData)) {
        var acquired = Parse(frame, answer, context)[frame.Name].AsDataFrame;
        Equal(new[] { acquired.MinRows, acquired.MaxRows }, new[] { rows, rows }, "rows of a selection whose cells below the data are empty");
        for (int i = 0; i < acquired.VariableCount; i++)
            if (acquired.Variables[i].Origin is WorksheetOrigin origin)
                Equal(new { origin.Column, origin.TopRow, origin.Rows }, new { columns[i].Column, TopRow = columns[i].FirstRow - 1, Rows = rows + (columns[i].HasTitle ? 1 : 0) }, "worksheet rows that are left");
        if (SupportsSliceMode(mode, embedded: false)) CheckAcquiredFrame(frame, context, columns, answer);
        foreach (string below in new[] { "*", "7" }) {
            var filled = RunPastData(columns, beyond);
            filled[^1] = filled[^1] with { Values = filled[^1].Values[..^1].Append(below).ToArray() };
            if (resolvedRows is int required) Refuses(frame, RectangleAnswer(filled), context, mode == DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows
                ? Formatting.PredictorRowCountMessage(filled[^1].Column, rows + beyond, required) : RowCounts(required, rows + beyond));
            else Equal(Parse(frame, RectangleAnswer(filled), context)[frame.Name].AsDataFrame.MaxRows, rows + beyond, "rows of a selection with " + below + " below the data");
        }
        pastDataCases.Add((id, mode, resolvedRows != null ? "ends where an earlier selection fixes the rows, unless something stands below them" : "ends at the data, unless something stands below them"));
    } else if (SupportsSliceMode(mode, embedded: false)) {
        CheckAcquiredFrame(frame, context, columns, answer, beyond);
        pastDataCases.Add((id, mode, KeepsRows(mode) ? "every selected row kept" : "ends at the data"));
    } else {
        // Text that is not read cell by cell above: the number of rows is what the selection decides.
        var acquired = Parse(frame, answer, context)[frame.Name].AsDataFrame;
        int expected = KeepsRows(mode) ? rows + beyond : EndsAtData(mode) ? rows : throw new Exception("Review the end of a worksheet selection in mode " + mode);
        Equal(new[] { acquired.MinRows, acquired.MaxRows }, new[] { expected, expected }, "rows of a selection run past its data");
        pastDataCases.Add((id, mode, KeepsRows(mode) ? "every selected row kept" : "ends at the data"));
    }
}
object WorksheetContract(string id, FrameParameter frame, JsonElement descriptor, ParameterBag context) {
    // Use the compiled template metadata. In particular, the authored mode is not always the reader used by the host.
    bool sliceMode = SupportsSliceMode(frame.SelectionMode, embedded: !frame.CanSelect);
    bool supportsSlices = frame.CanSelect && sliceMode;
    // Columns that are read together row by row cannot come from areas of their own (HostParameters.ReadFrame), so an area needs one column.
    if (frame.SelectionMode == DataAcquisitionMode.CategoryCombineAllColumns) Equal(frame.MaximumColumns(processor, context), 1, "columns of combined categories");
    bool canPivot = frame.ShouldAskForGroupId && frame.DataAcquisitionMode is DataAcquisitionMode.NumericReplaceMissing or DataAcquisitionMode.NumericSkipMissing;
    var minimum = frame.MinimumColumns(processor, context);
    var maximum = frame.MaximumColumns(processor, context);
    var predecessors = frame.SameLengthAsParameter?.ToArray() ?? Array.Empty<string>();
    var firstPresent = predecessors.FirstOrDefault(name => context.TryGetValue(name, out var parameter) && parameter != null);
    var match = firstPresent == null ? null : context[firstPresent];
    int? fixedRows = frame.HasLength ? frame.Length(processor, context) : null;
    int? resolvedRows = fixedRows ?? (match?.IsDataFrame == true && match.HasData ? match.AsDataFrame.MaxRows : (int?)null);
    const string singleArea = "Choose a single worksheet area for this input.";
    string route = !frame.CanSelect ? "entry-table" : supportsSlices ? "worksheet-slices" : "single-worksheet-shape";
    Equal(descriptor.GetProperty("kind"), "grid", "worksheet control");
    Equal(descriptor.GetProperty("mode"), frame.DataAcquisitionMode.ToString(), "authored mode");
    Equal(descriptor.GetProperty("minColumns"), minimum, "minimum columns");
    Equal(descriptor.GetProperty("maxColumns"), maximum, "maximum columns");
    Equal(descriptor.GetProperty("clearSelection"), frame.ShouldClearSelectionFirst, "clear preceding selection");
    Equal(descriptor.GetProperty("autoSelect"), frame.CanSelect && !frame.ShouldClearSelectionFirst, "preselected data");
    Equal(descriptor.GetProperty("equalLength"), frame.ColumnsAreSameLength, "equal-length columns");
    Equal(Optional(descriptor, "screen"), frame.CanSelect ? null : (bool?)true, "entry-table route");
    Equal(Optional(descriptor, "supportsSlices"), supportsSlices ? (bool?)true : null, "worksheet slices route");
    Equal(Optional(descriptor, "length"), resolvedRows, "row count constraint");
    Equal(Optional(descriptor, "groupIdentifiers"), !canPivot ? null : frame.GroupIdentifierMode == GroupIdentifierMode.TreatmentAndBlock ? "treatmentAndBlock" : "single", "groups by identifier route");

    // An incomplete slice answer must reach the correct gate before the host reads any cells.
    var columns = new[] { new { title = "Column 1", values = new[] { 1d } } };
    var slices = Array.Empty<object>();
    string refusal = !supportsSlices ? singleArea : minimum > 1 || maximum < 1
        ? $"Choose {minimum} to {maximum} columns." : "Choose one worksheet slice for each selected column.";
    Refuses(frame, new { columns, slices }, context, refusal);
    if (canPivot) Refuses(frame, new { columns, slices, layout = "long" }, context, "Choose a worksheet range for each group identifier and data role.");

    int rows = resolvedRows ?? 4;
    int width = Math.Max(2, minimum);
    var ordered = Enumerable.Range(0, width).Select(i => FixtureColumn(frame.SelectionMode, i,
        rows + (resolvedRows == null && !frame.ColumnsAreSameLength ? i % 2 : 0),
        9 + (i % 2 == 0 ? 24 : 0) + i * 4, hasTitle: i % 2 == 1, separate: true)).ToArray();
    if (supportsSlices) {
        var rectangle = Enumerable.Range(0, minimum).Select(i => FixtureColumn(frame.SelectionMode, i, rows, 2, hasTitle: true, separate: false)).ToArray();
        CheckAcquiredFrame(frame, context, rectangle, RectangleAnswer(rectangle));
        acquisitionCases.Add(id + " rectangle");
        if (width <= maximum) {
            if (resolvedRows is int required && frame.SelectionMode == DataAcquisitionMode.CategoryReplaceMissing) {
                // The blank last cells are left out, so these ranges are a row short of the earlier selection. * keeps no row of categories.
                Refuses(frame, SliceAnswer(ordered), context, RowCounts(required, required - 1));
                foreach (var column in ordered) column.Values[^1] = "*";
                Refuses(frame, SliceAnswer(ordered), context, RowCounts(required, required - 1));
                foreach (var column in ordered) column.Values[^1] = "Last level";
                boundaryCases.Add(id + " matched categories without a last one");
            }
            CheckAcquiredFrame(frame, context, ordered, SliceAnswer(ordered));
            acquisitionCases.Add(id + " ordered slices");
        } else {
            Refuses(frame, SliceAnswer(ordered), context, $"Choose {minimum} to {maximum} columns.");
            boundaryCases.Add(id + " too many slices");
        }
    } else {
        Refuses(frame, SliceAnswer(ordered), context, singleArea);
        boundaryCases.Add(id + " coherent area required");
    }

    if (frame.CanSelect)
        CheckSelectionPastData(id, frame, context, Enumerable.Range(0, minimum).Select(i => FixtureColumn(frame.SelectionMode, i, rows, 2, hasTitle: true, separate: false)).ToArray(), resolvedRows);

    worksheetContracts.Add((route, frame.SelectionMode));
    return new {
        route, authoredMode = frame.DataAcquisitionMode.ToString(), effectiveMode = frame.SelectionMode.ToString(),
        minimum, maximum, equalLength = frame.ColumnsAreSameLength, fixedRows, predecessors, firstPresent, resolvedRows,
        conditional = frame.HasAcquireIfTrue, clearSelection = frame.ShouldClearSelectionFirst,
        groupsByIdentifier = canPivot ? "ordered-role-ranges" : null
    };
}
DataFrame Frame(int width=3, int rows=6) {
    var frame=new DataFrame();for(int c=0;c<width;c++)frame.Variables.Add(new DoubleVariable(Enumerable.Range(1,rows).Select(r=>(double)(r+c)).ToArray(),"Variable "+(c+1)));return frame;
}
DataFrame Labels() {var f=new DataFrame();f.Variables.Add(new StringVariable(new[]{"First","Second","Third"},"Name"));f.Variables.Add(new StringVariable(new[]{"1","2","3"},"Value"));return f;}
IEnumerable<(Parameter p,string path)> Parameters(IEnumerable<Step> steps,string prefix="steps") {
    int i=0;foreach(var step in steps) {
        string path=prefix+"/"+(++i);
        if(step is ParametersStep ps) {int j=0;foreach(var p in ps.Parameters)yield return(p,path+"/parameters/"+(++j));}
        if(step is TestStep t) {foreach(var x in Parameters(t.TrueSteps,path+"/true"))yield return x;foreach(var x in Parameters(t.FalseSteps,path+"/false"))yield return x;}
        if(step is IterationStep it)foreach(var x in Parameters(it.Steps,path+"/iteration"))yield return x;
    }
}
ParameterBag Context(Operation operation) {
    var b=new ParameterBag();
    foreach(var (p,_) in Parameters(operation.Steps)) {
        if(p.Name==null)continue;
        object value=p switch {
            BooleanParameter=>true, IntegerParameter=>3, ConfidenceIntervalParameter=>.95,
            DoubleParameter=>2.5, DateParameter=>new DateTime(2026,1,2),
            OptionParameter o=>o.Options.FirstOrDefault()?.Value??"", StringParameter=>"Label",
            _=>Frame()
        }; b[p.Name]=FilledParameterFactory.Input(value);
        if(p is PickFromListParameter pick)b[pick.Source]=FilledParameterFactory.Output(Labels());
        if(p is EditGridParameter edit)b[edit.Source]=FilledParameterFactory.Output(Labels());
        if(p is PickVariablesParameter pickVars)b[pickVars.ParameterName]=FilledParameterFactory.Input(Frame());
    }
    foreach(var name in new[]{"ng","ycats","xcats","group-index","i","repeat"})b[name]=FilledParameterFactory.Output(3);
    foreach(var name in new[]{"a_min","natst-min","mx0","timesAdjustment"})b[name]=FilledParameterFactory.Output(1.5);
    foreach(var name in new[]{"variable_list","default_new_column_name"})b[name]=FilledParameterFactory.Output("Fixture");
    b["standardisation"]=FilledParameterFactory.Input("weight|age|male");b["age-unit"]=FilledParameterFactory.Input("year");
    b["stat_in"]=FilledParameterFactory.Output("Odds ratio");b["use_ratio"]=FilledParameterFactory.Output(true);
    return b;
}
IEnumerable<FrameParameter> Frames(string operation) =>
    Parameters(TemplateFactory.Operations[operation].Steps).Select(item => item.p).OfType<FrameParameter>();
FrameParameter FramePrompt(string operation, string name) => Frames(operation).Single(parameter => parameter.Name == name);

void WorksheetBoundaryFixtures() {
    const int rows = 6;
    var data = FramePrompt("WeightedUnivariateSummary", "data");
    var weights = FramePrompt("WeightedUnivariateSummary", "weights");
    var groups = new[] {
        FixtureColumn(data.SelectionMode, 0, rows, 3, hasTitle: true, separate: true),
        FixtureColumn(data.SelectionMode, 1, rows, 13, hasTitle: false, separate: true)
    };
    foreach (var order in new[] { groups, groups.Reverse().ToArray(), new[] { groups[0] with { Values = groups[0].Values[..^1] }, groups[1] } }) {
        var context = new ParameterBag();
        context.AddInput(data.Name, Parse(data, SliceAnswer(order), context)[data.Name].AsDataFrame);
        int requiredFirst = order.First(column => column.Values.Length == rows).DataFirstRow;
        int wrongFirst = order.First(column => column.DataFirstRow != requiredFirst).DataFirstRow;
        var correct = FixtureColumn(weights.SelectionMode, 2, rows, requiredFirst, hasTitle: false, separate: true);
        var wrong = correct with { DataFirstRow = wrongFirst };
        Equal(Describe(weights, context).GetProperty("matchedRows"),
            new { first = requiredFirst, last = requiredFirst + rows - 1 }, "first acquired slice supplies the matched rows");
        Refuses(weights, SliceAnswer(new[] { wrong }), context,
            Formatting.SelectedRowsMessage(wrong.Column, -1, wrongFirst - 1, wrong.LastRow - 1, requiredFirst - 1, correct.LastRow - 1));
        CheckAcquiredFrame(weights, context, new[] { correct }, SliceAnswer(new[] { correct }));
        boundaryCases.Add($"weights follow selection order ({requiredFirst}–{correct.LastRow})");
    }

    // Compacted observations must not claim a physical row for each surviving value.
    // Use the real skip-missing input, then supply it as the synthetic predecessor.
    var independent = FramePrompt("MannWhitney", "data");
    var deleted = new[] {
        FixtureColumn(independent.SelectionMode, 0, rows, 11, hasTitle: true, separate: true),
        FixtureColumn(independent.SelectionMode, 1, rows, 31, hasTitle: false, separate: true)
    };
    var compacted = new ParameterBag();
    compacted.AddInput(data.Name, Parse(independent, SliceAnswer(deleted), compacted)[independent.Name].AsDataFrame);
    var shifted = FixtureColumn(weights.SelectionMode, 0, rows, 40, hasTitle: false, separate: true);
    Equal(Describe(weights, compacted).GetProperty("length"), rows, "compacted observations retain a count");
    Equal(Optional(Describe(weights, compacted), "matchedRows"), null, "compacted observations have no row match");
    CheckAcquiredFrame(weights, compacted, new[] { shifted }, SliceAnswer(new[] { shifted }));
    boundaryCases.Add("compacted predecessor matches by count only");

    var predictors = FramePrompt("MultipleLinearRegression", "predictors");
    var regression = new ParameterBag();
    regression.AddInput("outcome", Parse(FramePrompt("MultipleLinearRegression", "outcome"), SliceAnswer(new[] { groups[0] }), regression)["outcome"].AsDataFrame);
    var predictor = FixtureColumn(predictors.SelectionMode, 0, rows, groups[0].DataFirstRow, hasTitle: false, separate: true);
    var misplacedText = FixtureColumn(DataAcquisitionMode.Text, 1, rows, groups[1].DataFirstRow, hasTitle: true, separate: true);
    Refuses(predictors, SliceAnswer(new[] { predictor, misplacedText }), regression,
        Formatting.PredictorRowsMessage(misplacedText.Column, misplacedText.FirstRow - 1, misplacedText.DataFirstRow - 1, misplacedText.LastRow - 1,
            groups[0].DataFirstRow - 1, groups[0].LastRow - 1));
    Refuses(predictors, SliceAnswer(new[] { predictor, misplacedText with { Values = misplacedText.Values[..^1] } }), regression,
        Formatting.PredictorRowCountMessage(misplacedText.Column, rows - 1, rows));
    var corrected = FixtureColumn(predictors.SelectionMode, 1, rows, groups[0].DataFirstRow, hasTitle: true, separate: true);
    CheckAcquiredFrame(predictors, regression, new[] { predictor, corrected }, SliceAnswer(new[] { predictor, corrected }));
    boundaryCases.Add("predictor length and physical rows validated before coding");

    var kappa = FramePrompt("Kappa", "weights");
    var kappaContext = Context(TemplateFactory.Operations["Kappa"]);
    var fixedRows = Enumerable.Range(0, 3).Select(i => FixtureColumn(kappa.SelectionMode, i, 3, 8 + 5 * i, hasTitle: true, separate: true)).ToArray();
    fixedRows[1] = fixedRows[1] with { Values = fixedRows[1].Values[..^1] };
    Refuses(kappa, SliceAnswer(fixedRows), kappaContext, RowCounts(3, 2, 3));
    boundaryCases.Add("every slice must meet the fixed row count");

    var paired = FramePrompt("TPaired", "data");
    var inconsistentHeading = new {
        source = fixtureSheet, worksheet = fixtureWorksheet,
        columns = groups.Select(column => new { title = column.Title, values = column.Values }),
        slices = groups.Select(column => new { column = column.Column, firstRow = column.FirstRow, lastRow = column.LastRow, hasTitle = !column.HasTitle })
    };
    Refuses(paired, inconsistentHeading, new ParameterBag(), "The values must match the selected worksheet rows after any heading is removed.");
    boundaryCases.Add("consumed title must agree with the number of supplied values");

    var unequal = new[] { groups[0], groups[1] with { Values = groups[1].Values[..^1] } };
    Refuses(paired, SliceAnswer(unequal), new ParameterBag(), "The groups have different numbers of observations. Choose groups of equal size, or accept padding with missing data.");
    boundaryCases.Add("unequal paired slices require affirmative padding consent");
}

void PredecessorFixture(string operation, string name, string option, string optionValue, string[] predecessorOrder, string available) {
    var parameters = Frames(operation);
    var parameter = parameters.Single(p => p.Name == name);
    var context = new ParameterBag();
    context.AddInput(option, optionValue);
    Equal(parameter.SameLengthAsParameter, predecessorOrder, "predecessor order in compiled template");
    Equal(parameter.AcquireIfTrue(processor, context), true, "active parameter in this branch");
    foreach (var predecessor in predecessorOrder)
        Equal(parameters.Single(p => p.Name == predecessor).AcquireIfTrue(processor, context), predecessor == available, "branch acquisition of " + predecessor);

    void Earlier(string key, int first, int count) {
        var frame = Frame(width: 1, rows: count);
        frame.Variables[0].Origin = new WorksheetOrigin("Fixture.xlsx", "Worksheet", 0, first - 1, count, DataAcquisitionMode.NumericPreserveRows, false, false, 0);
        context.AddInput(key, frame);
    }
    object Answer(int first, int count) => new {
        columns = new[] { new { title = "Values", values = Enumerable.Range(1, count).ToArray() } },
        range = new { columns = new[] { 1 }, firstRow = first, lastRow = first + count - 1 },
        worksheet = new { workbook = "Fixture.xlsx", sheet = 0, sheetName = "Worksheet", hasTitle = false }
    };
    void Match(int first, int count) {
        string label = operation + "/" + name + " " + first + "–" + (first + count - 1);
        var descriptor = Describe(parameter, context);
        Equal(descriptor.GetProperty("length"), count, "matched row count");
        Equal(descriptor.GetProperty("matchedRows"), new { first, last = first + count - 1 }, "matched worksheet rows");
        Equal(Parse(parameter, Answer(first, count), context)[name].AsDataFrame.MaxRows, count, "matching input accepted");
        Refuses(parameter, Answer(first, count - 1), context, RowCounts(count, count - 1));
        Refuses(parameter, Answer(first + 1, count), context, Formatting.SelectedRowsMessage(1, -1, first, first + count - 1, first - 1, first + count - 2));
        predecessorCases.Add(label);
    }

    Equal(Optional(Describe(parameter, context), "length"), null, "absent predecessors leave the count unset");
    Earlier(available, 8, 4);
    Match(8, 4);
    // Both present is a precedence control. The branch would acquire only one reference in normal use.
    Earlier(predecessorOrder[0], 3, 2);
    Match(3, 2);
}
// Every column that is matched to one asked for before it, whichever cells are blank and however far the selection reaches below the data: each
// value stays beside the one of its row, or the selection is refused. The selections are those of Windows (tests/Learning/FirstRowBlank.cs,
// TestMatchedToGroups), which are matched to a column of groups or labels; here also to a column of numbers.
(int questions, int selections, int refused) MatchedSelections() {
    int questions = 0, selections = 0, refusedOnes = 0;
    var newJob = engine.GetType("OperationJob")!.GetConstructors().Single();
    var commit = engine.GetType("HostParameters")!.GetMethod("Commit", BindingFlags.NonPublic|BindingFlags.Static)!;
    // A question whose blank last cells are missing values or empty labels, and not the end of the column.
    static bool KeepsBlanks(DataAcquisitionMode mode) => mode is DataAcquisitionMode.CategoryReplaceMissing or DataAcquisitionMode.Text;
    static bool Words(DataAcquisitionMode mode) => KeepsBlanks(mode) || mode is DataAcquisitionMode.CategoryCombineAllColumns or DataAcquisitionMode.GroupIdentifiers;
    static string Cell(IVariable variable, int i) => variable switch {
        ClassifierVariable c => c.Data[i] == Constant.MISSING ? "." : c.GroupWithId(c.Data[i]).Label,
        DoubleVariable d => d.Data[i] == Constant.MISSING ? "." : d.Data[i].ToString("R", CultureInfo.InvariantCulture),
        _ => variable.DataAsObject(i) is { } o && o.ToString() is { Length: > 0 } text ? text : "."
    };
    string Read(ParameterBag context, string name) => string.Join(";", context[name].AsDataFrame.Variables.Select(variable =>
        string.Join(",", Enumerable.Range(0, variable.Length).Select(i => Cell(variable, i)))).Distinct());
    // The rows from `from` to `to` of a worksheet column whose first cell of data stands in row 2.
    bool Taken(FrameParameter question, ParameterBag context, object operationHost, int column, string[] cells, int from, int to) {
        var columns = Enumerable.Range(column, Math.Max(1, question.MinimumColumns(processor, context))).Select(c => new WorksheetColumn("Column " + (c + 1),
            Enumerable.Range(from, to - from + 1).Select(row => row - 2 < cells.Length ? cells[row - 2] : "").ToArray(), c, from, true)).ToArray();
        var input = JsonSerializer.SerializeToElement(RectangleAnswer(columns));
        try {
            var filled = (ParameterBag)parse.Invoke(null, new object[] { question, input, processor, context, operationHost })!;
            commit.Invoke(null, new object[] { question, filled, context, operationHost, input });
            context.AddInput(question.Name, filled[question.Name].AsDataFrame);
            return true;
        } catch (TargetInvocationException error) when (error.InnerException is ArgumentException) { return false; }
    }
    foreach (var operation in TemplateFactory.Operations.Values.OrderBy(o => o.Name, StringComparer.Ordinal)) {
        var frames = Frames(operation.Name).Where(f => f.Name != null && f.CanSelect).ToArray();
        foreach (var then in frames)
            foreach (string name in then.SameLengthAsParameter?.ToArray() ?? Array.Empty<string>()) {
                if (frames.FirstOrDefault(f => f.Name == name) is not { } first) continue;
                questions++;
                foreach (var (what, last, shift, blank) in new (string, int, int, int[])[] {   // blank: 1 to 6 in the first column, 11 to 16 beside them
                    ("complete", 7, 0, Array.Empty<int>()), ("complete, whole columns", 12, 0, Array.Empty<int>()),
                    ("last value blank", 7, 0, new[] { 16 }), ("last value blank, whole columns", 12, 0, new[] { 16 }),
                    ("first value blank", 7, 0, new[] { 11 }), ("first value blank, whole columns", 12, 0, new[] { 11 }),
                    ("last of the first column blank", 7, 0, new[] { 6 }), ("last of the first column blank, whole columns", 12, 0, new[] { 6 }),
                    ("first of the first column blank", 7, 0, new[] { 1 }), ("both last blank, whole columns", 12, 0, new[] { 6, 16 }), ("one row out", 7, 1, Array.Empty<int>())
                }) {
                    selections++;
                    var context = Context(operation);
                    foreach (var frame in context.Pairs.Where(pair => pair.Value is { IsDataFrame: true }).Select(pair => pair.Key).ToArray()) context.Remove(frame);
                    object operationHost = Activator.CreateInstance(engine.GetType("OperationHost")!, newJob.Invoke(newJob.GetParameters()
                        .Select(given => given.Name switch { "id" => "matched", "operation" => operation, "preferences" => default(JsonElement), _ => given.DefaultValue }).ToArray()))!;
                    string[] beside = Enumerable.Range(1, 6).Select(i => blank.Contains(i) ? "" : (Words(first.SelectionMode) ? "g" : "") + (i + 1) / 2).ToArray(),
                        values = Enumerable.Range(11, 6 + shift).Select(i => blank.Contains(i) ? "" : i.ToString()).ToArray();
                    // A selection that stops short of the other, by a blank cell at one of its ends, can be refused. Not so groups and their values that are
                    // kept row by row, nor further groups or labels (Windows 5.4.35 and 5.4.19).
                    bool canStop = blank.Length > 0 && !(first.PreserveRowAlignment && Words(first.SelectionMode) && (then.PreserveRowAlignment || KeepsBlanks(then.SelectionMode)))
                        && !(KeepsBlanks(then.SelectionMode) && blank.All(i => i > 10));
                    bool taken = Taken(first, context, operationHost, 0, beside, 2, last);
                    string given = taken ? Read(context, name) : "refused", got = taken && (taken = Taken(then, context, operationHost, 5, values, 2 + shift, last + shift)) ? Read(context, then.Name) : "refused";
                    int rows = taken ? context[then.Name].AsDataFrame.MaxRows : 0;
                    bool inPlace = taken && rows == context[name].AsDataFrame.MaxRows && rows >= Enumerable.Range(1, 6).Last(i => beside[i - 1] != "" || values[i - 1] != "")
                        && got == string.Join(",", Enumerable.Range(0, rows).Select(i => i < 6 && values[i] != "" ? values[i] : "."));
                    if (!taken && blank.Length > 0) refusedOnes++;
                    if (what == "one row out" ? taken : !inPlace && !(!taken && canStop)) failures.Add($"{operation.Name}/{name} ({first.SelectionMode})/{then.Name} ({then.SelectionMode}), {what}: {given} | {got}");
                    // The rows that are recorded for it end with those that it goes with, and not with the selection. (A column of text that is selected
                    // past its end does not say which rows it has.)
                    else if (inPlace && first.SelectionMode != DataAcquisitionMode.Text && context[then.Name].AsDataFrame.Variables.Select(v => v.Origin).OfType<WorksheetOrigin>().Any(origin => origin.TopRow + origin.Rows != 1 + rows))
                        failures.Add($"{operation.Name}/{name}/{then.Name}, {what}: {rows} rows used, recorded to row {string.Join(",", context[then.Name].AsDataFrame.Variables.Select(v => v.Origin).OfType<WorksheetOrigin>().Select(origin => origin.TopRow + origin.Rows))}");
                }
            }
    }
    return (questions, selections, refusedOnes);
}
foreach(var operation in TemplateFactory.Operations.Values.OrderBy(o=>o.Name)) {
 foreach(var (p,path) in Parameters(operation.Steps)) {
    var id=operation.Name+"/"+path+"/"+p.GetType().Name+":"+p.Name;
    // These are routed before Describe, not silently missing descriptors.
    string route=p switch {
        Frame2DParameter=>"HostComplexData.Frame2D", GroupedCovarianceParameter=>"HostComplexData.GroupedCovariance",
        SpecialParameter s when s.SpecialType is "frame" or "report"=>"output destination",
        SpecialParameter s when s.SpecialType=="rubric"=>"report rubric",
        SpecialParameter s when s.SpecialType=="addedConstant"=>"OperationHost added constant",
        SpecialParameter s when s.SpecialType=="textToNumbers"=>"HostDataForms.TextCodes",
        SpecialParameter s when s.SpecialType=="scores"=>"HostAmendments.ScoresOptions", _=>null
    };
    if(route!=null) {results.Add(new{id,status="host-route",route});routed++;continue;}
    try {
        var context=Context(operation);
        if(p.Name!=null && p is not EditGridParameter) context.Remove(p.Name);
        if(p is SpecialParameter special && special.SpecialType=="1-to-n")context.AddInput(p.Name,Frame(1,3));
        var fresh=Describe(p,context);
        Equal(fresh.GetProperty("name"),p.Name,"parameter name");
        Equal(fresh.GetProperty("prompt"),p.Prompt(processor,context,p.Title??"Enter a value"),"prompt");
        Equal(fresh.GetProperty("skip"),p.CancelSkipsParameter,"skip action");
        if ((p is Double2By2Parameter or Double2By2ByKParameter or SpecialParameter) && fresh.GetProperty("kind").GetString() == "grid") {
            var separate = Enumerable.Range(0, 2).Select(i => FixtureColumn(DataAcquisitionMode.NumericReplaceMissing, i, 2,
                2 + i * 5, hasTitle: false, separate: true)).ToArray();
            Refuses(p, SliceAnswer(separate), context, "Choose a single worksheet area for this input.");
            boundaryCases.Add(id + " fixed or special table");
        }
        object retained=null; object defaultValue=null; object worksheet=null;
        switch(p) {
            case BooleanParameter b: defaultValue=b.DefaultValue(processor,context)??false;retained=!(bool)defaultValue;break;
            case ConfidenceIntervalParameter c: defaultValue=(c.DefaultValue(processor,context)??host.Preferences.DefaultConfidenceInterval)*100;retained=.975;break;
            case DoubleParameter n:
                defaultValue=n.DefaultValue(processor,context);retained=12.5;
                Equal(fresh.GetProperty("min"),n.MinimumValue(processor,context),"minimum");Equal(fresh.GetProperty("max"),n.MaximumValue(processor,context),"maximum");break;
            case IntegerParameter n: defaultValue=n.DefaultValue(processor,context);retained=7;break;
            case StringParameter s: defaultValue=s.DefaultValue(processor,context);retained="Retained text";Equal(fresh.GetProperty("maxLength"),s.MaxLength,"maximum text length");break;
            case DateParameter date:   // a day alone is shown without a midnight
                var start=date.HasDefaultValue?date.DefaultValue(processor,context):DateTime.Today;
                defaultValue=start.ToString(start.TimeOfDay==TimeSpan.Zero?"yyyy-MM-dd":"yyyy-MM-dd HH:mm:ss");retained=new DateTime(2024,5,6,13,14,15);break;
            case OptionParameter o:
                var available=o.Options.Where(x=>x.AvailableIf(processor,context)).ToArray();
                // As on Windows, a list that drops down opens at its first entry; buttons without a default open with none chosen.
                defaultValue=o.DefaultValue(processor,context)??(o.OptionFormatType==OptionFormatType.Dropdown?available.FirstOrDefault()?.Value:null);
                Equal(fresh.GetProperty("options").EnumerateArray().Select(x=>x.GetProperty("value").GetString()).ToArray(),available.Select(x=>x.Value).ToArray(),"available choices");
                retained=available.LastOrDefault()?.Value;break;
            case OptionsParameter o:
                foreach(var option in o.Options)context.AddInput(option.Name,!option.Selected);
                var choices=Describe(p,context).GetProperty("options").EnumerateArray().ToArray();
                for(int i=0;i<o.Options.Count;i++)Equal(choices[i].GetProperty("selected"),!o.Options[i].Selected,"retained tick "+o.Options[i].Name);
                break;
            case FrameParameter f:
                worksheet=WorksheetContract(id,f,fresh,context);
                context.AddInput(p.Name,Frame(2,4));var initialized=Describe(p,context);Equal(initialized.GetProperty("rows"),4,"prepared rows");Equal(initialized.GetProperty("initial").GetProperty("columns").GetArrayLength(),2,"prepared columns");break;
            case Double2By2Parameter t:
                context.AddInput(t.TopLeftName,1d);context.AddInput(t.TopRightName,2d);context.AddInput(t.BottomLeftName,3d);context.AddInput(t.BottomRightName,4d);
                var table=Describe(p,context);Equal(table.GetProperty("initial").GetProperty("columns").EnumerateArray().Select(c=>c.GetProperty("values").EnumerateArray().Select(x=>x.GetDouble()).ToArray()).ToArray(),new[]{new[]{1d,3d},new[]{2d,4d}},"retained 2×2 values");break;
            case PickVariablesParameter pick:
                Equal(fresh.GetProperty("defaultValue"),pick.PreSelectVariables?Enumerable.Range(0,Math.Min(pick.MinimumVariables,context[pick.ParameterName].AsDataFrame.VariableCount)).ToArray():Array.Empty<int>(),"preselected variables");break;
            case PickFromListParameter pick:
                Equal(fresh.GetProperty("defaultValue"),pick.AllowMultiple||pick.IncludeNoneEntry?Array.Empty<int>():new[]{0},"initial list selection");
                if(pick.AllowMultiple)Parse(p,Array.Empty<int>(),context);
                if(pick.IncludeNoneEntry&&!pick.AllowMultiple)Equal(Parse(p,Array.Empty<int>(),context).Count,0,"none omits reference parameter");break;
        }
        if(retained!=null) {
            // Random seeds cannot be compared twice because their defaults are generated afresh.
            bool generated=p is IntegerParameter seed && seed.DefaultValueExpression?.Body?.Contains("DefaultSeed") == true;
            if(!generated)Equal(fresh.GetProperty("defaultValue"),defaultValue,"fresh default");
            context.AddInput(p.Name,retained);var restored=Describe(p,context);
            bool forced=p is RangeParameter range && range.ForceDefault;
            var expected=forced?defaultValue:p is ConfidenceIntervalParameter?(double)retained*100:p is DateParameter?((DateTime)retained).ToString("yyyy-MM-dd HH:mm:ss"):retained;
            if(!generated)Equal(restored.GetProperty("defaultValue"),expected,"retained default / force-default");
            if(!generated)Control(restored);
            // Calculated outputs must never seed an input merely because their names match.
            context[p.Name]=FilledParameterFactory.Output(retained);
            if(!generated)Equal(Describe(p,context).GetProperty("defaultValue"),defaultValue,"output is not a retained input");
        }
        else Control(fresh);
        checkedCount++;results.Add(worksheet==null ? new{id,status="pass"} : (object)new{id,status="pass",worksheet});
    } catch(Exception error) {
        while(error is TargetInvocationException && error.InnerException!=null)error=error.InnerException;
        failures.Add(id+": "+error.Message);results.Add(new{id,status="fail",error=error.Message});
    }
 }
}
foreach (var (operation, name, option, value, predecessors, available) in new[] {
    ("ContractFrequencies", "covariates", "type", "response-covariates", new[] { "categories", "responses" }, "responses"),
    ("ExpandFrequencies", "totals", "mode", "resprops-totals-covariates", new[] { "responders", "resprops" }, "resprops"),
    ("ExpandFrequencies", "covariates", "mode", "resprops-totals-covariates", new[] { "categories", "responders", "resprops" }, "resprops")
}) {
    try { PredecessorFixture(operation, name, option, value, predecessors, available); }
    catch (Exception error) { failures.Add(operation + "/" + name + " predecessors: " + (error.InnerException ?? error).Message); }
}
var matched = MatchedSelections();
try { WorksheetBoundaryFixtures(); }
catch (Exception error) { failures.Add("Worksheet acquisition boundaries: " + (error.InnerException ?? error).Message); }

string report=args.FirstOrDefault()??"form-descriptors.json";
var worksheetRoutes = worksheetContracts.GroupBy(item => item).OrderBy(group => group.Key.route).ThenBy(group => group.Key.mode)
    .Select(group => new { group.Key.route, effectiveMode = group.Key.mode.ToString(), count = group.Count() }).ToArray();
File.WriteAllText(report,JsonSerializer.Serialize(new{operations=TemplateFactory.Operations.Count,checkedCount,routed,failures=failures.Count,results,worksheetRoutes,predecessorCases,acquisitionCases,boundaryCases,
    pastDataCases=pastDataCases.Select(item => new { item.id, mode = item.mode.ToString(), item.outcome })},new JsonSerializerOptions{WriteIndented=true}));
File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report))!,"form-controls.json"),JsonSerializer.Serialize(controls.Values));
foreach(var error in failures.Take(25))Console.WriteLine("FAIL "+error);
Console.WriteLine($"Descriptor audit: {checkedCount} passed, {routed} explicit host routes, {failures.Count} failed; {report}");
Console.WriteLine($"Worksheet selections: {worksheetContracts.Count} compiled frame contracts and {predecessorCases.Count} matched-predecessor cases.");
Console.WriteLine($"Worksheet acquisition: {acquisitionCases.Count} accepted payloads, {boundaryCases.Count} boundary cases.");
Console.WriteLine($"Matched selections: {matched.questions} questions, {matched.selections} selections, {matched.refused} of them with a blank cell refused.");
Console.WriteLine($"Worksheet selections past the data: {pastDataCases.Count} prompts. " + string.Join("; ", pastDataCases.GroupBy(item => (item.mode, item.outcome))
    .OrderBy(group => group.Key.mode).Select(group => $"{group.Key.mode} {group.Key.outcome} {group.Count()}")) + ".");
return failures.Count==0?0:1;

record WorksheetColumn(string Title, string[] Values, int Column, int DataFirstRow, bool HasTitle) {
    public int FirstRow => DataFirstRow - (HasTitle ? 1 : 0);
    public int LastRow => DataFirstRow + Values.Length - 1;
}
