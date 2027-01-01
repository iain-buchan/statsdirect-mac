using System;
using RoundTripNumber = StatsDirect.Formulas.RoundTripNumber;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.Json;
using StatsDirect.Builtins;
using StatsDirect.Charting.Scales;
using StatsDirect.Data;
using StatsDirect.Expressions;
using StatsDirect.Numerics;
using StatsDirect.Templates;

// Mac equivalents of input controls that live in the Windows shell, not numerics.
internal static class HostDataForms {
    // Text to Numbers. A code can be any number, such as 0.5, and text without a code becomes a missing value (Windows ctlTextToNumbers).
    internal static ParameterBag TextCodes(OperationJob job, ParameterBag context) {
        var data=context["data"].AsDataFrame;
        var labels=data.Variables.Cast<StringVariable>().SelectMany(v=>v.Data).Where(s=>!string.IsNullOrWhiteSpace(s)&&s!="*").Distinct().ToArray();
        var codes=new Dictionary<string,double>();
        HostAmendments.Form(job,"Assign numeric codes",labels.Select((s,i)=>HostAmendments.Field("c"+i,s,(i+1).ToString(CultureInfo.InvariantCulture),"text")).ToArray(),v=>{
            codes.Clear();
            for(int i=0;i<labels.Length;i++) {
                string typed=Typed(v,"c"+i);
                if(typed=="")continue;
                if(!double.TryParse(typed,NumberStyles.Float,CultureInfo.InvariantCulture,out double code)||!double.IsFinite(code))
                    throw new ArgumentException($"\"{typed}\" is not a number. Enter a number as the code for \"{labels[i]}\".");
                codes[labels[i]]=code;
            }
        },"Text without a code becomes a missing value.");
        var output=new DataFrame();foreach(var v in data.Variables.Cast<StringVariable>())output.Variables.Add(new DoubleVariable(v.Data.Select(s=>s!=null&&codes.TryGetValue(s,out var n)?n:Constant.MISSING).ToArray(),v.Title));
        var result=new ParameterBag();result.AddOutput("output",output);return result;
    }
    static string Typed(JsonElement answer,string name) => answer.TryGetProperty(name,out var v)?(v.ValueKind==JsonValueKind.String?v.GetString():v.GetRawText()).Trim():"";
    static object Select(string name,string label,string value,(string value,string label)[] choices,string dependsOn=null,params string[] on) =>
        new {name,label,defaultValue=value,kind="select",options=choices.Select(c=>new {c.value,c.label}).ToArray(),enabledWhen=dependsOn==null?null:new {name=dependsOn,values=on}};
    static object When(string name,string label,object value,string kind,string dependsOn,params string[] on) => new {name,label,defaultValue=value,kind,enabledWhen=new {name=dependsOn,values=on}};
    // The ages at which the groups of the Windows window for categorising start (frmCategorise). An age of 15 belongs to the group that starts at 15.
    static readonly Dictionary<string,double[]> Ages=new() {
        ["ages-15-5"]=Enumerable.Range(3,15).Select(i=>5.0*i).ToArray(), ["ages-15-10"]=Enumerable.Range(0,8).Select(i=>15.0+10*i).ToArray(),
        ["ages-1-5"]=Enumerable.Range(1,17).Select(i=>5.0*i).Prepend(1).ToArray(), ["ages-6"]=new double[]{1,5,15,35,65,75}
    };
    static readonly Dictionary<string,int> Quantiles=new() { ["quartiles"]=4, ["quintiles"]=5, ["deciles"]=10, ["tertiles"]=3 };
    // Categorise, with the groupings, limits and labels of Windows, and also boundaries that are typed.
    internal static ParameterBag Categorise(OperationJob job,OperationHost host,CategoriseOptions options,ParameterBag context) {
        var sorted=options.Data.Data.Where(n=>n!=Constant.MISSING).Order().Prepend(0).ToArray(); // the readings in order, from place 1
        int n=sorted.Length-1;
        if(n==0)throw new ArgumentException("Select at least one observed value.");
        const int steps=10;
        var scale=LinearAxisScaler.v_axis(sorted[1],sorted[n],steps);
        double[] limits=null;bool startsAtLimit=false;
        var answer=HostAmendments.Form(job,"Categorise data into groups",new[]{
            Select("groups","Groups","quartiles",new[]{("quartiles","Quartiles (4 groups)"),("quintiles","Quintiles (5 groups)"),("deciles","Deciles (10 groups)"),("tertiles","Tertiles (3 groups)"),
                ("ages-15-5","Ages <15... 5 yearly to 85+"),("ages-15-10","Ages <15... 10 yearly to 85+"),("ages-1-5","Ages <1... 5 yearly to 85+"),("ages-6","Ages <1, 1-4, 5-14, 15-34, 35-64, 65-74, 75+"),
                ("interval","User-defined interval"),("boundaries","Boundaries that you enter")}),
            Select("cuts","Calculate cuts","1",new[]{("1","Method 1"),("2","Method 2")},"groups",Quantiles.Keys.ToArray()),
            When("minimum","Minimum",Math.Round(scale.MinimumScaleValue,14),"number","groups","interval"),
            When("interval","Step size (interval)",Math.Round(scale.Interval,14),"number","groups","interval"),
            When("intervals","Number of intervals",steps,"integer","groups","interval"),
            When("boundaries","Upper boundaries, separated by commas",RoundTripNumber.Text(sorted.Skip(1).Average()),"text","groups","boundaries"),
            HostAmendments.Field("title","Title",options.Title,"text"),
            HostAmendments.Field("key","Save key and counts",false,"boolean")
        },a=>{
            string groups=Typed(a,"groups");
            startsAtLimit=Ages.ContainsKey(groups);
            if(startsAtLimit)limits=Ages[groups];
            else if(Quantiles.TryGetValue(groups,out int k))limits=Enumerable.Range(1,k-1).Select(i=>GroupLimits.Quantile(sorted,n,i,k,Typed(a,"cuts")=="2")).ToArray();
            else if(groups=="interval") {
                if(!Finite(Typed(a,"minimum"),out double minimum)||!Finite(Typed(a,"interval"),out double interval)||!Finite(Typed(a,"intervals"),out double count)||!(interval>0)||count<2||count!=Math.Truncate(count))
                    throw new ArgumentException("Enter a minimum, an interval above 0 and two or more intervals.");
                if(count>1000)throw new ArgumentException("Enter 1,000 intervals or fewer.");
                limits=Enumerable.Range(1,(int)count-1).Select(i=>GroupLimits.Step(minimum,interval,i)).ToArray();
            } else {
                var typed=Typed(a,"boundaries").Split(',').Select(s=>Finite(s,out double x)?x:double.NaN).ToArray();
                if(typed.Any(double.IsNaN))throw new ArgumentException("Enter numeric boundaries separated by commas.");
                if(typed.Zip(typed.Skip(1),(x,y)=>x<y).Any(ok=>!ok))throw new ArgumentException("Use strictly increasing boundaries.");
                if(typed.Length>1000)throw new ArgumentException("Enter 1,000 boundaries or fewer.");
                limits=typed;
            }
        },"A value on a boundary belongs to the group below it. In age groups it belongs to the group that starts there: 15 is in 15-19. Codes start at 1, and missing values stay missing.");
        double[] from1=limits.Prepend(0).ToArray();int last=limits.Length;
        options.PassX=options.Data.Data.Select(x=>x==Constant.MISSING?x:GroupLimits.Group(x,from1,last,startsAtLimit)).ToArray();
        string from=startsAtLimit?">= ":"> ",to=startsAtLimit?"< ":"<= ";
        var categories=Enumerable.Range(0,last+1).Select(i=>i==0?to+RoundTripNumber.Text(limits[0]):i==last?from+RoundTripNumber.Text(limits[^1]):from+RoundTripNumber.Text(limits[i-1])+"; "+to+RoundTripNumber.Text(limits[i])).ToArray();
        var counts=Enumerable.Range(1,last+1).Select(i=>options.PassX.Count(x=>x==i)).ToArray();
        // The groups and their counts stand in the Windows window. Here they are shown in the report, and in the worksheet if that is chosen.
        host.Html.Append("<table><tr><th>Code</th><th>").Append(WebUtility.HtmlEncode(options.Data.Title)).Append("</th><th>Count</th></tr>");
        for(int i=0;i<categories.Length;i++)host.Html.Append("<tr><td>").Append(i+1).Append("</td><td>").Append(WebUtility.HtmlEncode(categories[i])).Append("</td><td>").Append(counts[i]).Append("</td></tr>");
        host.Html.Append("</table>");
        options.Title=Typed(answer,"title");
        if(answer.GetProperty("key").ValueKind==JsonValueKind.True) { options.Categories=categories;options.Counts=counts; }
        return context;
    }
    static bool Finite(string typed,out double number) => double.TryParse(typed,NumberStyles.Float,CultureInfo.InvariantCulture,out number)&&double.IsFinite(number);
    // Extract, by the shared rule (SubsetRule): with one column of data, its readings in the rows that a rule about other columns takes; with
    // several, all their values, those for which the rule holds being replaced.
    internal static ParameterBag Extract(OperationJob job,OperationHost host,ExtractionOptions options) {
        var result=new ParameterBag();
        if(options.IdentifiersFrame==null) {
            Calcit finder=null,replacement=null;
            HostAmendments.Form(job,"Replace matching values",new[]{
                HostAmendments.Field("expression","Enter an expression/rule for the values to replace (example: X < 0)","","text"),
                HostAmendments.Field("replacement","Enter an expression for their replacement (example: X + 100, or \"\" for blank)","","text")},v=>{
                string find=Typed(v,"expression"),by=Typed(v,"replacement");
                if(find=="")throw new ArgumentException("Enter an expression for the values to replace, such as X < 0.");
                if(by=="")throw new ArgumentException("Enter an expression for the replacement, such as X + 100, or \"\" for blank.");
                try { finder=new Calcit(find,new[]{DataType.Double},false);replacement=new Calcit(by,new[]{DataType.Double},false); }
                catch(Exception e) { throw new ArgumentException("Invalid expression. "+e.Message); }
            },"All other values are kept.");
            result.AddOutput("extracted",SubsetRule.Replace(options.DataFrame,finder,replacement));return result;
        }
        var readings=(DoubleVariable)options.DataFrame.Variables[0];var identifiers=options.IdentifiersFrame;
        string rule=null;bool[] taken=null;int undecided=0;
        var answer=HostAmendments.Form(job,"Extract matching rows",new[]{
            HostAmendments.Field("expression","Enter an expression/rule for extracting your variable (example: X1=1 and X2<>0 and X3>20)","X1=","text"),
            HostAmendments.Field("positions","Keep row positions the same as in the original data",false,"boolean")},v=>{
            rule=Typed(v,"expression");
            if(rule=="X1="||!Enumerable.Range(1,identifiers.VariableCount).Any(j=>rule.Contains("X"+j)))throw new ArgumentException("Invalid expression, you must enter an expression such as X1>0 or X1=1 etc.");
            try { taken=SubsetRule.Rows(readings,identifiers,rule,out undecided); }
            catch(Exception e) { throw new ArgumentException("Invalid expression. "+e.Message); }
        },options.IdentifierNames);
        bool positions=answer.TryGetProperty("positions",out var kept)&&kept.ValueKind==JsonValueKind.True;
        var extracted=positions?readings.Data.Select((x,r)=>taken[r]?x:Constant.MISSING).ToArray():readings.Data.Where((x,r)=>taken[r]).ToArray();
        int matches=taken.Count(t=>t);
        host.Html.Append("<p>").Append(WebUtility.HtmlEncode(matches+" data points out of "+readings.Length+" match your expression."+
            (undecided==0?"":undecided==1?" One is left out for a blank identifier.":" "+undecided+" are left out for blank identifiers."))).Append("</p>");
        var output=new DataFrame{Name="Extracted data"};
        output.Variables.Add(new DoubleVariable(extracted,options.Title+" {"+SubsetRule.WithTitles(rule,identifiers)+"}"));
        result.AddOutput("extracted",output);return result;
    }
    internal static ParameterBag Sort(OperationJob job,OperationHost host,ParameterBag context) {
        var data=context["data"].AsDataFrame;
        var a=HostAmendments.Form(job,"Sort data",new[]{HostAmendments.Field("column","Sort by column number",1,"integer",1,data.VariableCount),HostAmendments.Field("descending","Descending (0 = no, 1 = yes)",0,"integer",0,1)},v=>{
            double c=HostParameters.Number(v.GetProperty("column")),d=HostParameters.Number(v.GetProperty("descending"));if(c<1||c>data.VariableCount||c!=Math.Truncate(c)||d!=0&&d!=1)throw new ArgumentException("Choose a valid column and sort direction.");
        },"StatsDirect for Mac opens a sorted copy of the selected columns in a new worksheet; the original stays as it is. Include every column that must stay aligned.");
        var key=data.Variables[(int)HostParameters.Number(a.GetProperty("column"))-1];
        var indices=Enumerable.Range(0,data.MaxRows);bool numeric=indices.All(r=>r>=key.Length||double.TryParse(RoundTripNumber.ObjectText(key.DataAsObject(r),CultureInfo.CurrentCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out _));
        var comparer=System.Collections.Generic.Comparer<int>.Create((x,y)=>{
            string l=x<key.Length?RoundTripNumber.ObjectText(key.DataAsObject(x),CultureInfo.CurrentCulture):"",r=y<key.Length?RoundTripNumber.ObjectText(key.DataAsObject(y),CultureInfo.CurrentCulture):"";
            return numeric&&double.TryParse(l,NumberStyles.Float,CultureInfo.InvariantCulture,out var ln)&&double.TryParse(r,NumberStyles.Float,CultureInfo.InvariantCulture,out var rn)?ln.CompareTo(rn):StringComparer.CurrentCulture.Compare(l,r);
        });
        var rows=(HostParameters.Number(a.GetProperty("descending"))==1?indices.OrderByDescending(i=>i,comparer):indices.OrderBy(i=>i,comparer)).ToArray();
        host.Frames.Add(HostParameters.FrameOutput(TakeRows(data,rows,"Sorted data"),false));return context;
    }
    internal static ParameterBag Filter(OperationJob job,OperationHost host,ParameterBag context) {
        var data=context["data"].AsDataFrame;
        var a=HostAmendments.Form(job,"Filter worksheet rows",new[]{HostAmendments.Field("column","Filter column number",1,"integer",1,data.VariableCount),HostAmendments.Field("match","Keep rows containing this text (blank keeps all)","","text")},v=>{
            double c=HostParameters.Number(v.GetProperty("column"));if(c<1||c>data.VariableCount||c!=Math.Truncate(c))throw new ArgumentException("Choose a valid column.");
        },"StatsDirect for Mac opens the matching rows in a new worksheet; the original stays as it is, and no rows are hidden.");
        int column = (int)HostParameters.Number(a.GetProperty("column")) - 1;
        var key = data.Variables[column];
        string match = a.GetProperty("match").GetString();
        // The form receives texts, including calculated numbers. Only numbers lose their last figures for a short search.
        // The worksheet marks a column that needs this with textRows, listing its numeric-looking literal texts.
        HashSet<int> words = null;
        var input = host.WorksheetSelections.FirstOrDefault(s => ReferenceEquals(s.frame, data)).input;
        if (input.ValueKind == JsonValueKind.Object && input.TryGetProperty("columns", out var columns)) {
            // LeaveOutBlankColumns may have removed empty columns before the filter column was chosen.
            var selected = columns.GetArrayLength() == data.VariableCount ? columns[column] :
                columns.EnumerateArray().Where(c => c.GetProperty("values").EnumerateArray().Any(v => !string.IsNullOrWhiteSpace(v.ToString()))).ElementAt(column);
            if (selected.TryGetProperty("textRows", out var textRows) && textRows.ValueKind == JsonValueKind.Array)
                words = textRows.EnumerateArray().Select(row => row.GetInt32()).ToHashSet();
        }
        bool many = match.Count(char.IsDigit) > 15;
        bool Has(object cell) => RoundTripNumber.ObjectText(cell, CultureInfo.CurrentCulture).Contains(match, StringComparison.CurrentCultureIgnoreCase);
        bool Matches(int row) {
            object cell = row < key.Length ? key.DataAsObject(row) : "";
            if (many) return Has(cell);
            if (cell is not double x && (words == null || words.Contains(row) || cell is not string { Length: > 16 } text ||
                text.AsSpan().IndexOfAny('.', 'e', 'E') < 0 || !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out x))) return Has(cell);
            return x == Constant.MISSING ? Has(cell) : Has(HostParameters.FirstFigures(x)) || Has(HostParameters.ShownNumber(x));
        }
        var rows = Enumerable.Range(0, data.MaxRows).Where(Matches).ToArray();
        host.Frames.Add(HostParameters.FrameOutput(TakeRows(data,rows,"Filtered data"),false));return context;
    }
    static DataFrame TakeRows(DataFrame data,int[] rows,string name) {
        var output=new DataFrame{Name=name};
        foreach(var v in data.Variables) {
            if(v is DoubleVariable numbers)output.Variables.Add(new DoubleVariable(rows.Select(r=>r<v.Length?numbers.Data[r]:Constant.MISSING).ToArray(),v.Title));
            else output.Variables.Add(new StringVariable(rows.Select(r=>r<v.Length?RoundTripNumber.ObjectText(v.DataAsObject(r),CultureInfo.InvariantCulture):"").ToArray(),v.Title));
        }
        return output;
    }
}
