// Checks the Mac descriptor contract against the Windows InlineParameterPreparer
// semantics for every XML parameter, including parameters inside conditional steps.
// This is a descriptor audit with controlled contexts, not a numerical branch replay.
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using StatsDirect.Data;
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
    DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows => true,
    DataAcquisitionMode.GroupIdentifiers or DataAcquisitionMode.CategoryCombineAllColumns or DataAcquisitionMode.TextWithFormulae or
    DataAcquisitionMode.TextNoTitles or DataAcquisitionMode.NumericCodingTextToCategories or DataAcquisitionMode.NumericCodingTextToDummies or
    DataAcquisitionMode.Variant => false,
    DataAcquisitionMode.NotSet when embedded => false,
    _ => throw new Exception("Review the worksheet route for acquisition mode " + mode)
};
object WorksheetContract(FrameParameter frame, JsonElement descriptor, ParameterBag context) {
    // Use the compiled template metadata. In particular, the authored mode is not always the reader used by the host.
    bool sliceMode = SupportsSliceMode(frame.SelectionMode, embedded: !frame.CanSelect);
    bool supportsSlices = frame.CanSelect && sliceMode;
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
    if (canPivot) Refuses(frame, new { columns, slices, layout = "long" }, context, singleArea);

    worksheetContracts.Add((route, frame.SelectionMode));
    return new {
        route, authoredMode = frame.DataAcquisitionMode.ToString(), effectiveMode = frame.SelectionMode.ToString(),
        minimum, maximum, equalLength = frame.ColumnsAreSameLength, fixedRows, predecessors, firstPresent, resolvedRows,
        conditional = frame.HasAcquireIfTrue, clearSelection = frame.ShouldClearSelectionFirst,
        groupsByIdentifier = canPivot ? "single-worksheet-shape" : null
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
void PredecessorFixture(string operation, string name, string option, string optionValue, string[] predecessorOrder, string available) {
    var parameters = Parameters(TemplateFactory.Operations[operation].Steps).Select(item => item.p).OfType<FrameParameter>();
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
        Refuses(parameter, Answer(first, count - 1), context, $"The data must have {count} rows, matching the earlier selection.");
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
        object retained=null; object defaultValue=null; object worksheet=null;
        switch(p) {
            case BooleanParameter b: defaultValue=b.DefaultValue(processor,context)??false;retained=!(bool)defaultValue;break;
            case ConfidenceIntervalParameter c: defaultValue=(c.DefaultValue(processor,context)??host.Preferences.DefaultConfidenceInterval)*100;retained=.975;break;
            case DoubleParameter n:
                defaultValue=n.DefaultValue(processor,context);retained=12.5;
                Equal(fresh.GetProperty("min"),n.MinimumValue(processor,context),"minimum");Equal(fresh.GetProperty("max"),n.MaximumValue(processor,context),"maximum");break;
            case IntegerParameter n: defaultValue=n.DefaultValue(processor,context);retained=7;break;
            case StringParameter s: defaultValue=s.DefaultValue(processor,context);retained="Retained text";Equal(fresh.GetProperty("maxLength"),s.MaxLength,"maximum text length");break;
            case DateParameter date: defaultValue=(date.HasDefaultValue?date.DefaultValue(processor,context):DateTime.Today).ToString("yyyy-MM-dd HH:mm:ss");retained=new DateTime(2024,5,6,13,14,15);break;
            case OptionParameter o:
                defaultValue=o.DefaultValue(processor,context);var available=o.Options.Where(x=>x.AvailableIf(processor,context)).ToArray();
                Equal(fresh.GetProperty("options").EnumerateArray().Select(x=>x.GetProperty("value").GetString()).ToArray(),available.Select(x=>x.Value).ToArray(),"available choices");
                retained=available.LastOrDefault()?.Value;break;
            case OptionsParameter o:
                foreach(var option in o.Options)context.AddInput(option.Name,!option.Selected);
                var choices=Describe(p,context).GetProperty("options").EnumerateArray().ToArray();
                for(int i=0;i<o.Options.Count;i++)Equal(choices[i].GetProperty("selected"),!o.Options[i].Selected,"retained tick "+o.Options[i].Name);
                break;
            case FrameParameter f:
                worksheet=WorksheetContract(f,fresh,context);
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
string report=args.FirstOrDefault()??"form-descriptors.json";
var worksheetRoutes = worksheetContracts.GroupBy(item => item).OrderBy(group => group.Key.route).ThenBy(group => group.Key.mode)
    .Select(group => new { group.Key.route, effectiveMode = group.Key.mode.ToString(), count = group.Count() }).ToArray();
File.WriteAllText(report,JsonSerializer.Serialize(new{operations=TemplateFactory.Operations.Count,checkedCount,routed,failures=failures.Count,results,worksheetRoutes,predecessorCases},new JsonSerializerOptions{WriteIndented=true}));
File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report))!,"form-controls.json"),JsonSerializer.Serialize(controls.Values));
foreach(var error in failures.Take(25))Console.WriteLine("FAIL "+error);
Console.WriteLine($"Descriptor audit: {checkedCount} passed, {routed} explicit host routes, {failures.Count} failed; {report}");
Console.WriteLine($"Worksheet selections: {worksheetContracts.Count} compiled frame contracts and {predecessorCases.Count} matched-predecessor cases.");
return failures.Count==0?0:1;
