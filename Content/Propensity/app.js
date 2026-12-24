// The design is fitted locally without passing outcomes to the propensity model.
// Every selection invalidates downstream results. The regression is deferred until Run.
(() => {
"use strict";
const $ = s => document.querySelector(s), host = window.chrome.webview;
const esc = v => String(v ?? "").replace(/[&<>"']/g,c=>({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[c]));
const fmt = (v,d=2) => Number.isFinite(v) ? (v!==0 && (Math.abs(v)<.5*10**-d || Math.abs(v)>1e9) ? v.toExponential(2) :
    v.toLocaleString("en-GB",{minimumFractionDigits:d,maximumFractionDigits:d})) : "—";
const pct = (v,d=1)=>fmt(v*100,d)+"%";
const sum = a=>a.reduce((x,y)=>x+y,0);
// An empty cell is missing, and so is an asterisk, StatsDirect's mark for missing data.
const coded = v=>{const t=String(v??"").trim();return t==="*"?"":t;};
const unique = a=>Array.from(new Set(a.map(coded).filter(Boolean))).sort();
const numeric = v=>typeof v==="number" && Number.isFinite(v);
const option = (v,label,sel)=>'<option value="'+esc(v)+'"'+(v===sel?' selected':'')+'>'+esc(label)+'</option>';
const choose = (id,label,items,sel)=>'<label>'+esc(label)+'<select id="'+id+'">'+items.map(([v,t])=>option(v,t,sel)).join("")+'</select></label>';
const check = (id,label,on)=>'<label class="check"><input type="checkbox" id="'+id+'"'+(on?' checked':'')+'><span>'+label+'</span></label>';
const btn = (id,label,style="",disabled=false)=>'<button id="'+id+'" data-do="'+id+'" class="'+style+'"'+(disabled?' disabled':'')+'>'+label+'</button>';
const intro = (name,help)=>'<div class="intro"><h1>'+name+'</h1><p>'+help+'</p></div>';
const metric = (label,value)=>'<div><small>'+esc(label)+'</small><span class="value">'+esc(value)+'</span></div>';
const table = (heads,rows)=>'<table><thead><tr>'+heads.map(h=>'<th>'+h+'</th>').join("")+'</tr></thead><tbody>'+
    rows.map(row=>'<tr>'+row.map(x=>'<td>'+x+'</td>').join("")+'</tr>').join("")+'</tbody></table>';
const targets = {
    ATT:["People who received treatment","Average treatment effect in the treated","1","e / (1 − e)"],
    ATE:["Everyone in the study population","Average treatment effect","1 / e","1 / (1 − e)"],
    ATO:["People with overlapping treatment choices","Average treatment effect in the overlap population","1 − e","e"]
};
const kinds = {linear:"Linear",quadratic:"Linear + squared",spline:"Natural spline (3 df)",factor:"Categorical"};
const steps = ["Variables","Coding","Study design","Score model","Balance","Outcome"];
// The job training example on the Example workbook's Regression sheet. Its columns are found by heading, wherever they stand.
const exampleNames = ["Training ID","Training","Age (training)","Education","Race (training)","Married","No diploma","Earnings 1974","Earnings 1975","Earnings 1978"];
const columns = new Map();
let lesson=[],data,s,step,fit,tab,historyList,exam,seenBalance,seenOverlap,accepted,focusVar,busy=false,exclusionsOK=false;
let stale=false,reloading=false,pairPage=0,pairOrder="gap",pairQuery="";
const matching=()=>s.method==="match";
const methodName=()=>matching()?"matching":"weighting";
const finalStep=()=>matching()?"Paired outcome":s.method?"Regression":"Outcome";
const afterLabel=()=>matching()?"Matched":"Weighted";
const col = x=>columns.get(x);
const title = x=>col(x)?.name??"";
const levels = x=>col(x)?.levels??[];
const ref = ()=>levels(s.exposure).find(x=>x!==s.treated)??"";
const roles = ()=>[s.exposure,s.outcome,s.id].filter(Boolean);
const selected = ()=>[...roles(),...s.vars.map(v=>v.letter)];
const binary = ()=>s.scale==="binary";
const reviewedSample = ()=>!!fit&&(!fit.z.drops.length||exclusionsOK);
const demo = ()=>exam && title(s.exposure)==="Training" && title(s.outcome)==="Earnings 1978" && s.treated==="1";
const note = (message,ok=false)=>{
    const n=$("#notice");n.hidden=!message;n.textContent=message;n.className=ok?"good":"";
};
function invalidate(modelOnly=false){
    fit=null;seenBalance=false;seenOverlap=false;accepted=false;focusVar=0;tab=0;
    if(!modelOnly){historyList=[];exclusionsOK=false;}
}
let role="exposure",search="",requestRole=null;
const names={exposure:"Treatment or exposure",outcome:"Outcome",baseline:"Baseline variables",id:"Identifier"};
const tips={
    exposure:"Select the column that distinguishes the two groups at the start of follow-up.",
    outcome:"Select the response measured after treatment. You will specify the type of outcome next.",
    baseline:"Select one or more characteristics measured before treatment. Include likely confounders and predictors of the outcome.",
    id:"Select a unique person identifier if available. This column is checked for duplicates and kept out of the model."
};
function setup(){
    s={exposure:"",outcome:"",id:"",target:"",treated:"",scale:"",event:"",vars:[],left:"",right:"",plan:"",
       method:"",order:"",useCaliper:null,caliper:"",confirmStudy:false};
    role="exposure";search="";requestRole=null;
    invalidate();go(0);
}
function staleDisplay(message){
    stale=true;busy=false;requestRole=null;
    if(!data){
        $("#source").textContent="Propensity Scores and Regression";
        $("main").innerHTML='<div class="wrap">'+intro("Check the source worksheet","Use the worksheet tab to prepare your data, then return here and choose Reload worksheet. For a worked example, open the Example workbook and choose Regression.")+'</div>';
    }
    $("main").inert=true;$("nav").inert=true;
    $("#action").innerHTML=btn("reload","Reload worksheet","primary");
    $("#tools").innerHTML=btn("helpBtn","Help","link")+btn("close","Close","link");
    note(message||"The worksheet has changed. Reload and review the analysis before continuing.");
}
function receive(m){
    if(m.type==="help"){help();return;}
    if(m.type==="selection"||m.type==="cancelled"){
        const requested=requestRole;
        if(stale||!requested||step!==0)return;
        requestRole=null;busy=false;draw(true);
        if(m.type==="selection")assign(requested,m.letters);
        return;
    }
    if(m.type==="stale"){reloading=false;staleDisplay(m.message);return;}
    if(m.type==="reported"){
        busy=false;if(stale)return;
        draw(true);note(m.message||"Result added to the report.",true);return;
    }
    if(m.type==="error"){
        requestRole=null;
        if(stale){reloading=false;staleDisplay(m.message);return;}
        busy=false;
        if(data)draw(true);
        else{
            $("#source").textContent="Propensity Scores and Regression";
            $("main").innerHTML='<div class="wrap">'+intro("Check your worksheet","Use headings in row 1 and one row per person below. The Help chapter includes a worked example.")+'</div>';
            $("#tools").innerHTML=btn("helpBtn","Help","link");
        }
        note(m.message||"The analysis could not be opened.");return;
    }
    if(m.type!=="sheet")return;
    const reload=reloading&&!!data;
    // A new column can move a duplicate heading into the old address. Only
    // reuse assignments that identify the same unique heading in both sheets.
    const repeated=(cols,name)=>cols.filter(c=>c.name.toLowerCase()===name.toLowerCase()).length>1;
    const ambiguous=reload&&selected().some(k=>repeated(data.columns,title(k))||repeated(m.columns,title(k)));
    const restore=reload&&!ambiguous&&data.sheet===m.sheet&&selected().every(k=>m.columns.some(c=>c.letter===k&&c.name===title(k)));
    $("main").inert=false;$("nav").inert=false;
    stale=false;reloading=false;busy=false;
    data=m;columns.clear();
    for(const c of data.columns){
        c.levels=unique(c.values);
        c.isNumeric=c.values.every(v=>!coded(v)||numeric(v));
        columns.set(c.letter,c);
    }
    lesson=m.example?exampleNames.map(name=>data.columns.find(c=>c.name===name)?.letter):[];
    exam=lesson.length>0 && lesson.every(Boolean);
    $("#source").innerHTML="<b>Propensity Scores and Regression</b>"+esc(m.book)+" &nbsp; / &nbsp; "+esc(m.sheet);
    if(restore){
        s.treated="";s.scale="";s.event="";s.confirmStudy=false;
        for(const v of s.vars)v.kind="";
        s.left=s.right="";search="";role="exposure";
        invalidate();go(0);note("Worksheet reloaded. Check the coding and sample again before fitting.",true);
    }else{
        setup();
        if(reload)note(ambiguous?"An assigned heading is duplicated. Choose your columns again.":
            "The headings or worksheet changed. Choose your columns again.");
    }
}
function bound(key){
    return key==="baseline"?s.vars.map(v=>v.letter):s[key]?[s[key]]:[];
}
function assignmentChanged(key){
    if(key==="exposure")s.treated="";
    if(key==="outcome"){s.scale="";s.event="";}
    if(key==="baseline")s.left=s.right="";
    s.confirmStudy=false;
    invalidate();
}
function assign(key,letters){
    if(!Array.isArray(letters)||!letters.length||letters.some(k=>!col(k)))throw Error("Select a worksheet column with a heading in row 1.");
    const uniqueKeys=Array.from(new Set(letters));
    if(key!=="baseline"&&uniqueKeys.length!==1)throw Error("Select one column for "+names[key].toLowerCase()+".");
    if(key==="baseline"&&uniqueKeys.length+s.vars.length>59)throw Error("Choose at most 59 baseline columns. Categorical variables may need more than one model term.");
    const used=uniqueKeys.find(k=>selected().includes(k));
    if(used)throw Error(used+" · "+title(used)+" is already assigned. Remove it from its current role before using it again.");
    if(key==="baseline")s.vars.push(...uniqueKeys.map(letter=>({letter,kind:""})));
    else s[key]=uniqueKeys[0];
    assignmentChanged(key);
    role=!s.exposure?"exposure":!s.outcome?"outcome":"baseline";
    const previous=$("#pool")?.scrollTop||0,typed=search.trim()!=="";
    search="";draw(true);
    if(!typed){
        $("#pool").scrollTop=previous;
        const nextButton=$("#pool button:not(:disabled)");
        const last=document.querySelector('[data-column="'+uniqueKeys.at(-1)+'"]');
        const neighbour=last?.nextElementSibling;
        (neighbour&&!neighbour.disabled?neighbour:nextButton)?.focus({preventScroll:true});
    }
    else $("#search").focus({preventScroll:true});
}
function removeColumn(k){
    const key=Object.keys(names).find(t=>bound(t).includes(k));
    if(!key)return;
    if(key==="baseline")s.vars=s.vars.filter(v=>v.letter!==k);
    else s[key]="";
    role=key;assignmentChanged(key);draw(true);
}
function baselineHeadingProblem(){
    const seen=new Map();
    for(const letter of bound("baseline")){
        const name=title(letter).toLowerCase();
        if(seen.has(name))return "Baseline columns "+seen.get(name)+" and "+letter+" have the same heading. Remove one or give each a distinct heading in row 1 and reload the worksheet.";
        seen.set(name,letter);
    }
    return "";
}
function variableProblem(){
    if(!s.exposure||!s.outcome)return "Choose both the treatment and outcome columns.";
    if(exam&&selected().some(k=>lesson.includes(k))&&selected().some(k=>!lesson.includes(k)))
        return "The training study and the other Regression examples describe different people. Choose columns from one study.";
    if(exam&&s.vars.some(v=>["Training ID","Earnings 1978"].includes(title(v.letter))))
        return "Training ID and follow-up earnings are not baseline characteristics. Remove them from the propensity model.";
    if(levels(s.exposure).length!==2)return title(s.exposure)+" must have exactly two observed treatment values. Check the selected column and missing-value codes.";
    if(!s.vars.length)return "Choose at least one baseline variable measured before treatment.";
    if(new Set(selected()).size!==selected().length)return "Each column must have a single role.";
    return baselineHeadingProblem();
}
function variables(){
    const rolesHTML=Object.entries(names).map(([key,label])=>{
        const chosen=bound(key);
        const hint=key==="baseline"?"Select one or more columns":key==="id"?"Optional":"Select one column";
        return '<div class="assignment'+(key===role?' current':'')+'"><button data-role="'+key+'" data-bound="'+chosen.join(",")+'" aria-pressed="'+(key===role)+'">'+
            '<span>'+label+(key==="baseline"&&chosen.length?' ('+chosen.length+')':"")+'</span><span class="muted">'+(chosen.length?(key==="baseline"?"Add columns":"Replace"):hint)+'</span></button>'+
            (chosen.length?'<div class="chosen">'+chosen.map(k=>'<div class="tag"><span>'+esc(k+" · "+title(k))+'</span><button class="link" data-remove="'+k+'" aria-label="Remove '+esc(title(k))+'">×</button></div>').join("")+'</div>':"")+'</div>';
    }).join("");
    return intro("Select variables from your worksheet","Choose a heading below or use Select on worksheet. All columns must refer to the same people in the same row order.")+
        '<div class="grid pickgrid"><section class="panel sheetpanel"><div class="line"><h2>'+esc(data.sheet)+' worksheet</h2><span class="help">'+data.columns.length+' columns</span></div>'+
        '<div class="prompt" role="status">Select '+(role==="baseline"?"baseline variables (one or more columns)":names[role].toLowerCase()+" (one column)")+'</div><label class="filter"><input type="search" id="search" aria-label="Find a column by heading or letter" value="'+esc(search)+'" placeholder="Find a heading or column letter"></label>'+
        '<div id="pool" aria-label="Worksheet columns"></div><div class="sheetbuttons">'+btn("pick","Select on worksheet…")+btn("useSelection","Use worksheet selection")+'</div>'+
        '<small>Selections identify columns. All data rows below the headings in row 1 are considered.</small></section>'+
        '<section class="panel rolepanel"><div class="line"><h2>Variable roles</h2><span class="help">'+selected().length+' selected</span></div>'+
        '<div class="note" aria-live="polite"><b>'+names[role]+'</b><div>'+tips[role]+'</div></div>'+rolesHTML+
        '<small>To change a role, select its name and choose another column. Use × to remove a column.</small></section></div>';
}
function pool(){
    const list=$("#pool");if(!list)return;
    const q=search.toLowerCase().trim();
    const available=data.columns.filter(c=>!q||c.name.toLowerCase().includes(q)||c.letter.toLowerCase().includes(q));
    if(q)available.sort((a,b)=>Number(b.letter.toLowerCase()===q)-Number(a.letter.toLowerCase()===q));
    list.innerHTML=available.map(c=>{
        const used=Object.keys(names).find(k=>bound(k).includes(c.letter));
        return '<button data-column="'+c.letter+'"'+(used?' disabled':'')+'><span class="letter">'+c.letter+'</span><span>'+esc(c.name)+'</span>'+
            '<span class="slot">'+(used?names[used]:"")+'</span></button>';
    }).join("")||'<p>No matching headings. Check the active worksheet and row 1.</p>';
}
function codingProblem(){
    if(!s.treated||!levels(s.exposure).includes(s.treated))return "Choose the treatment value to define the treated group.";
    if(!s.scale)return "Choose a continuous or binary outcome.";
    if(binary()&&(levels(s.outcome).length!==2||!s.event))return "Select an outcome with two levels and choose the event value.";
    if(!binary()&&!col(s.outcome).isNumeric)return "Continuous outcomes require numeric cells. For a two-level response choose Binary.";
    if(s.vars.some(v=>!v.kind))return "Specify whether each baseline variable is continuous or categorical.";
    const bad=s.vars.find(v=>v.kind!=="factor"&&!col(v.letter).isNumeric);
    if(bad)return title(bad.letter)+" contains text. Check the column or choose Categorical.";
    return "";
}
function coding(){
    const row=v=>{
        const k=v.letter;
        const type=v.kind==="factor"?"factor":v.kind?"continuous":"";
        return '<div class="typeRow"><div><b>'+esc(k+" · "+title(k))+'</b><small>'+
            (levels(k).length<=5?esc(levels(k).join(", "))||"No data":levels(k).length+" distinct values")+'</small></div>'+
            '<select aria-label="Coding for '+esc(title(k))+'" id="type'+k+'">'+option("","Choose type",type)+option("continuous","Continuous",type)+option("factor","Categorical",type)+'</select></div>';
    };
    return intro("How are the variables coded?","Define which group is treated and what the outcome measures. Check how each baseline variable should enter the model.")+
        '<div class="grid"><section class="panel stack"><h2>'+esc(s.exposure+" · "+title(s.exposure))+'</h2>'+
        choose("treated","Which value means treated?",[["","Choose the treated value"],...levels(s.exposure).map(x=>[x,x])],s.treated)+
        (s.treated?'<div class="note">Compare <b>'+esc(s.treated)+'</b> with <b>'+esc(ref())+'</b> as the control.</div>':"")+
        '<h2>'+esc(s.outcome+" · "+title(s.outcome))+'</h2>'+
        choose("scale","Outcome type",[["","Choose the outcome type"],["continuous","Continuous"],["binary","Binary"]],s.scale)+
        (binary()?(levels(s.outcome).length===2?choose("event","Which value indicates the event?",[["","Choose the event"],...levels(s.outcome).map(x=>[x,x])],s.event):
            '<div class="caution">The outcome must contain exactly two observed values to be binary.</div>'):"")+
        '<small>Use continuous for measurements such as earnings. Use binary for an event that either occurred or did not occur.</small></section>'+
        '<section class="panel"><div class="line"><h2>Baseline variables</h2>'+btn("detect","Suggest types")+'</div>'+
        '<p>Check numeric codes carefully. A number may represent a category such as treatment centre.</p>'+s.vars.map(row).join("")+'</section></div>';
}
function problem(){
    return variableProblem()||codingProblem()||(!s.method?"Choose matching or weighting.":
        !s.target||matching()&&s.target!=="ATT"?"Choose the population your estimate should describe.":
        !s.confirmStudy?"Review the timing of the measurements and independence of the study rows.":"");
}
function methodChoices(){
    const choice=(code,hint)=>'<label class="choice"><input type="radio" id="'+code+'" name="method" value="'+code+'"'+(s.method===code?' checked':'')+
        '><span>'+(code==="match"?"Matching":"Weighting")+'<small>'+hint+'</small></span></label>';
    return '<div class="method"><h2>How should the groups be compared?</h2><div class="two">'+
        choice("weight","Reweight observations to represent a target population.")+
        choice("match","Pair each treated person with one similar control, without reuse.")+'</div></div>';
}
function study(){
    const z=sample();
    return intro("Who should the comparison describe?","Define eligibility at treatment assignment. Align the start of follow-up for both groups and check that your baseline variables precede treatment.")+
    '<div class="grid"><div class="stack"><section class="panel">'+methodChoices()+
    (s.method?'<h2>Target population</h2>'+Object.entries(targets).filter(([code])=>!matching()||code==="ATT").map(([code,[name,description]])=>'<label class="choice"><input type="radio" name="target" id="target'+code+'" value="'+code+'"'+(s.target===code?' checked':'')+
        '><span>'+name+'<small>'+description+' ('+code+')</small></span></label>').join("")+
        (matching()?'<p class="help">If some treated people have no suitable match, the estimate applies to the matched subset.</p>':""):'<small>Select a method to see the available target populations.</small>')+'</section>'+
    '<div class="note"><b>Which causes should you account for?</b><p>Use your causal diagram and subject knowledge. Consider causes of treatment and outcome. Adjusting for a consequence of treatment can remove part of the effect.</p></div></div>'+
    '<div class="stack"><section class="panel stack"><h2>Study sample</h2>'+flow(z)+
    '<small>Blank rows are ignored. An empty cell or an asterisk (*) is a missing value. A missing value in any chosen column excludes that row from both stages. Consider whether exclusions could affect the comparison.</small>'+
    '<details><summary>Missing values by group</summary>'+missingTable(z)+(z.drops.length?'<p>Excluded worksheet rows &nbsp;'+countRows(z.drops)+'</p>':"")+'</details>'+
    (z.error?'<div class="caution">'+esc(z.error)+'</div>':"")+
    (z.drops.length?'<div class="caution">'+check("exclusions","Use "+z.rows.length+" complete rows after excluding "+z.drops.length+".",exclusionsOK)+'</div>':"")+
    '<label>Eligibility, timing and follow-up (optional)<textarea id="plan" rows="3" maxlength="700" placeholder="Who was eligible, when did treatment begin and when was the outcome measured?">'+esc(s.plan)+'</textarea></label>'+
    check("confirmStudy","Each row represents an independent person. I have checked the timing of treatment, baseline variables and follow-up.",s.confirmStudy)+'</section></div></div>';
}
function sample(){
    const keys=selected(),rows=[],drops=[],unknown=[],counts=[0,0],before=[0,0],ids=new Set();
    const missing=Object.fromEntries(keys.map(k=>[k,[0,0,0]]));
    let error="";
    for(let i=0;i<col(s.exposure).values.length;i++){
        const value=k=>coded(col(k).values[i]);
        if(!keys.some(k=>value(k)))continue;
        const g=value(s.exposure)===""?2:Number(value(s.exposure)===s.treated);
        if(g===2)unknown.push(i);else before[g]++;
        const blanks=keys.filter(k=>!value(k));
        for(const k of blanks)missing[k][g]++;
        if(s.id && value(s.id)){
            if(ids.has(value(s.id)))error="A person identifier occurs more than once. This analysis requires independent observations.";
            ids.add(value(s.id));
        }
        if(blanks.length){drops.push(i);continue;}
        rows.push(i);counts[g]++;
    }
    if(!error && Math.min(...counts)<2)error="At least two complete observations are needed in each group.";
    if(!s.vars.length)error="Choose at least one baseline variable.";
    return {rows,drops,before,counts,missing,unknown:unknown.length,error};
}
const countRows = a=>a.slice(0,24).map(i=>i+2).join(", ")+(a.length>24?" …":"");
function flow(z){
    return table(["Study sample","Treated","Control","Uncoded","Total"],[
        ["With any selected data",z.before[1],z.before[0],z.unknown,z.rows.length+z.drops.length],
        ["Excluded",z.before[1]-z.counts[1],z.before[0]-z.counts[0],z.unknown,z.drops.length],
        ["Complete",z.counts[1],z.counts[0],0,z.rows.length]]);
}
function missingTable(z){
    return table(["Missing values","Treated","Control","Uncoded"],selected().map(k=>[esc(k+" · "+title(k)),...([1,0,2].map(i=>z.missing[k][i]))]));
}
function specOf(z,includeEffect){
    const items=s.vars.map(v=>({letter:v.letter,kind:v.kind,name:title(v.letter),levels:v.kind==="factor"?unique(z.rows.map(i=>col(v.letter).values[i])):null}));
    const ix=k=>s.vars.findIndex(v=>v.letter===k);
    return {exposure:s.exposure,treated:s.treated,control:ref(),outcome:s.outcome,binary:binary(),event:s.event,id:s.id,
        target:s.target,vars:items,rows:z.rows.map(i=>i+2),interaction:s.left&&s.right?[ix(s.left),ix(s.right)]:null,includeEffect};
}
function formula(){
    if(s.vars.some(v=>!v.kind||v.kind==="continuous"))return "Choose a model term for each continuous variable.";
    const text=s.vars.map(({letter:k,kind})=>kind==="linear"?title(k):title(k)+" ("+kinds[kind].toLowerCase()+")");
    if(s.left&&s.right)text.push(title(s.left)+" × "+title(s.right));
    return title(s.exposure)+" ~ "+text.join(" + ");
}
function weights(){
    const t=targets[s.target];
    return '<b>'+s.target+' weights</b><p>For propensity score <i>e</i>, use <b>'+t[2]+'</b> for treated people and <b>'+t[3]+'</b> for controls. No weights are trimmed.</p>';
}
function matchOptions(){
    const limit=(id,t,on)=>'<label class="check"><input type="radio" name="limit" id="'+id+'"'+(s.useCaliper===on?" checked":"")+'>'+t+'</label>';
    return '<div class="stack matchopts"><h3>One control per treated person</h3>'+
        choose("order","Order of treated people",[["","Choose the matching order"],["largest","Highest propensity score first"],["data","Worksheet row order"]],s.order)+
        '<div class="line">'+limit("noCaliper","No caliper",false)+limit("useCaliper","Use a caliper",true)+'</div>'+
        (s.useCaliper?'<label>Maximum distance in standard deviations of the logit<input type="number" step="any" min="0" id="caliper" value="'+esc(s.caliper)+'"></label>'+
            '<small>Match on the log odds of treatment. A tighter limit can exclude treated people. Review who remains.</small>':
            '<small>A caliper limits the distance within a pair. Without it the nearest available control may still be far away.</small>')+'</div>';
}
function model(){
    const z=sample(),choices=[["","None"],...s.vars.map(v=>[v.letter,title(v.letter)])];
    const factors=s.vars.filter(v=>v.kind==="factor").map(v=>{
        const k=v.letter,levels=unique(z.rows.map(i=>col(k).values[i]));
        return [esc(title(k)),esc(levels[0]),levels.length<=25?esc(levels.slice(1).join(", ")):"Over 25 levels"];
    });
    return intro("Estimate the probability of treatment","Fit logistic regression using baseline information. Change a term to address poor balance, keeping the outcome out of view.")+
    '<div class="grid"><section class="panel stack"><div class="line"><h2>Baseline terms</h2><small>'+z.rows.length+' complete rows</small></div>'+
    (s.vars.some(v=>v.kind!=="factor")?'<div class="line"><small>Choose a term for each continuous variable.</small>'+btn("allLinear","Set all to linear")+'</div>':"")+'<div>'+
    s.vars.map(({letter:k,kind})=>'<div class="var"><span>'+esc(title(k))+'</span>'+
        (kind==="factor"?'<small>'+esc(unique(z.rows.map(i=>col(k).values[i])).length)+' levels</small>':
        '<select id="term'+k+'" aria-label="'+esc(title(k))+' term">'+option("","Choose a term",kind==="continuous"?"":kind)+Object.entries(kinds).slice(0,3).map(([v,t])=>option(v,t,kind)).join("")+'</select>')+'<span></span></div>').join("")+
    '</div><div><h3>Optional interaction</h3><div class="two">'+choose("left","First term",choices,s.left)+choose("right","Second term",choices,s.right)+'</div></div></section>'+
    '<div class="stack"><section class="panel stack"><h2>Propensity model</h2><div class="preview">'+esc(formula())+'</div><div>'+(matching()?matchOptions():weights())+'</div>'+
    (factors.length?'<details><summary>Check reference categories</summary>'+table(["Column","Reference","Other levels"],factors)+'</details>':"")+
    '<small>A natural spline allows a smooth, curved association with treatment. Select it only for a continuous variable with enough distinct values.</small></section>'+
    '<div class="note">'+(matching()?'A control is used once. Compare how different distance limits affect balance and the number matched.':'An accurate prediction of treatment does not guarantee balance. Inspect each baseline variable before estimating the effect.')+'</div>'+
    (historyList.length?'<section class="panel"><h2>Earlier fits</h2>'+comparisons()+'</section>':"")+'</div></div>';
}
const quantile=(v,q)=>{const t=(v.length-1)*q,i=Math.floor(t);return v[i]+(t-i)*((v[i+1]??v[i])-v[i]);};
function estimate(){
    const z=sample();
    if(problem()||z.error||z.drops.length&&!exclusionsOK)throw Error("Review the study sample before fitting.");
    if(s.vars.some(v=>!v.kind||v.kind==="continuous"))throw Error("Choose a term for every continuous baseline variable.");
    if(matching()&&!s.order)throw Error("Choose the order in which treated people will be matched.");
    if(matching()&&s.useCaliper===null)throw Error("Choose whether to limit the distance within each pair.");
    if(Boolean(s.left)!==Boolean(s.right)||s.left&&s.left===s.right)throw Error("Choose two different terms for the interaction, or set both to None.");
    const caliper=matching()&&s.useCaliper?Number(s.caliper):null;
    if(caliper!==null&&(!Number.isFinite(caliper)||caliper<=0))throw Error("Enter a positive caliper in standard deviations of the logit, or turn the limit off.");
    const rule=matching()?{order:s.order,caliper}:null;
    const values=k=>z.rows.map(i=>col(k).values[i]);
    const a=values(s.exposure).map(v=>Number(coded(v)===s.treated)),spec=specOf(z,false);
    const vars=spec.vars.map(v=>({name:v.name,kind:v.kind,values:values(v.letter).map(x=>v.kind==="factor"?coded(x):x)}));
    const design=IPW.fit({a,vars,target:s.target,interaction:spec.interaction,matching:rule});
    const {ps,w,balance}=design;
    const arms=[0,1].map(g=>{
        const p=ps.filter((_,i)=>a[i]===g).sort((x,y)=>x-y);
        const weights=w.filter((_,i)=>a[i]===g).sort((x,y)=>x-y),total=sum(weights);
        return {n:p.length,lo:p[0],hi:p.at(-1),tail:p.filter(v=>v>.8).length,max:weights.at(-1),med:quantile(weights,.5),
            p95:quantile(weights,.95),p99:quantile(weights,.99),share:weights.at(-1)/total,ess:total**2/sum(weights.map(v=>v*v))};
    });
    const outside=arms.map((u,g)=>ps.filter((v,i)=>a[i]===g&&(v<arms[1-g].lo||v>arms[1-g].hi)).length);
    const bad=b=>b.smd1==null || Math.abs(b.smd1)>.1;
    const flagged=balance.filter(bad);
    const diff=b=>b.smd1==null?Infinity:Math.abs(b.smd1);
    const worst=balance.slice().sort((x,y)=>diff(y)-diff(x))[0];
    const max=Math.max(...arms.map(x=>x.max));
    const details=matching()?pairDetails(design,z,a):null;
    const signature=JSON.stringify([s.vars,s.left,s.right,s.target,rule]);
    const summary={name:formula(),signature,rule,n:details?.pairs.length,kinds:s.vars.map(v=>v.kind),left:s.left,right:s.right,ess:arms[0].ess,max,
        age:balance.find(b=>b.label==="Age (training)")?.smd1,young:balance.find(b=>b.label==="Under 25")?.smd1,
        diploma:balance.find(b=>b.label==="No diploma = 1")?.smd1,largest:worst.smd1,flags:flagged.length};
    let idx=historyList.findIndex(v=>v.signature===signature);
    if(idx<0){idx=historyList.length;historyList.push(summary);}
    fit={z,a,design,arms,outside,flagged,worst,max,idx,details};
    pairQuery="";pairPage=0;pairOrder="gap";
    focusVar=balance.indexOf(worst);tab=0;seenBalance=true;seenOverlap=false;accepted=false;
    go(4);
}
function comparisons(full=false,print=false){
    const mixed=historyList.some(v=>v.rule);
    const specs=historyList.map((v,i)=>{
        const terms=v.kinds.map((kind,j)=>kind==="factor"||kind==="linear"?"":title(s.vars[j].letter)+" "+kinds[kind].toLowerCase()).filter(Boolean);
        if(v.left)terms.push(title(v.left)+" × "+title(v.right));
        const settings=v.rule?"Match · "+(v.rule.order==="largest"?"highest first":"row order")+" · "+(v.rule.caliper===null?"no caliper":v.rule.caliper+" SD"):"Weight · "+s.target;
        const id=(i+1)+" · "+(mixed?settings+" · ":"")+esc(terms.join(", ")||"Main effects");
        return [print?id:'<button class="link" data-recall="'+i+'" title="'+esc(v.name)+'">'+id+'</button>',
            ...(demo()&&full?[v.age,v.young,v.diploma].map(x=>fmt(x,3)):[]),v.flags,
            ...(mixed?[v.n??"—",fmt(Math.abs(v.largest??NaN),3)]:[fmt(v.ess,1),fmt(v.max)])];
    });
    return table(["Fit",...(demo()&&full?["Age SMD","Under 25 SMD","No diploma SMD"]:[]),"Flagged",...(mixed?["Pairs","Max |SMD|"]:["Control ESS","Max weight"])],specs);
}
const arm=g=>g?"Treated":"Control";
function weightTable(){
    return table(["Group","People","Effective n","Median","95th","99th","Maximum","Top share"],
        [1,0].map(g=>{const u=fit.arms[g];return [arm(g),u.n,fmt(u.ess,1),...[u.med,u.p95,u.p99,u.max].map(x=>fmt(x,3)),pct(u.share)];}));
}
function pairDetails(design,z,a){
    const {ps,w,matching:{pairs,width}}=design;
    const logit=p=>Math.log(p/(1-p));
    const index=i=>z.rows[i]+2;
    const records=pairs.map(([i,j],k)=>({k:k+1,i,j,gap:Math.abs(ps[i]-ps[j]),logGap:Math.abs(logit(ps[i])-logit(ps[j]))}));
    const distance=v=>width==null?v.gap:v.logGap;
    const sorted=records.slice().sort((x,y)=>distance(y)-distance(x)||index(x.i)-index(y.i));
    const unmatched=[[],[]];
    for(let i=0;i<a.length;i++)if(!w[i])unmatched[a[i]].push(i);
    return {pairs:records,sorted,unmatched,width,median:quantile(sorted.map(distance).reverse(),.5),max:distance(sorted[0])};
}
function population(){
    if(matching()&&fit.details.unmatched[1].length)return "Effect in the matched subset of treated people";
    return targets[s.target][1]+" ("+s.target+")";
}
function matchedFlow(){
    const n=fit.details.pairs.length;
    return table(["Group","Before matching","Matched","Unmatched","Retained"],
        [1,0].map(g=>[arm(g),fit.arms[g].n,n,fit.details.unmatched[g].length,pct(n/fit.arms[g].n)]));
}
function describeMatch(){
    const d=fit.details,count=d.pairs.length,lost=d.unmatched[1].length;
    return "One-to-one nearest-neighbour matching without replacement, "+
        (s.order==="data"?"in worksheet order. ":"highest propensity score first. ")+
        (d.width==null?"Nearest propensity score, without a caliper. ":
            "Nearest logit with a caliper of "+Number(s.caliper)+" standard deviations ("+fmt(d.width,5)+" logit units). ")+
        (lost?"Only "+count+" of "+fit.arms[1].n+" treated people were matched. The comparison applies to this subset. ":
            "Every treated person has a match. ")+
        "Median and maximum absolute "+(d.width==null?"score":"logit")+" gaps were "+fmt(d.median,5)+" and "+fmt(d.max,5)+".";
}
function pairsPanel(){
    const u=fit.details.unmatched;
    return '<section class="panel stack"><div><h2>Check individual matches</h2><p>'+esc(describeMatch())+'</p></div>'+
        '<div class="two">'+choose("pairOrder","Show",[["gap","Largest distance first"],["row","Treated worksheet row"],["treated","Unmatched treated ("+u[1].length+")"],["control","Unmatched controls ("+u[0].length+")"]],pairOrder)+
        '<label>Find a worksheet row'+(s.id?" or identifier":"")+'<input type="search" id="pairQuery" value="'+esc(pairQuery)+'" placeholder="Enter a row number'+(s.id?' or part of an ID':'')+'"></label></div>'+
        '<div id="pairItems" class="summary"></div><small>Identifiers stay in this view. The report summarises the matches. Use Continue in R for the full table of matched worksheet rows.</small></section>';
}
function renderPairs(){
    const box=$("#pairItems");if(!box)return;
    const {pairs,sorted,unmatched}=fit.details,{ps}=fit.design;
    const pair=pairOrder==="row"||pairOrder==="gap", g=pairOrder==="treated"?1:0;
    const rows=pair?(pairOrder==="gap"?sorted:pairs):unmatched[g];
    const row=i=>fit.z.rows[i]+2,id=i=>s.id?coded(col(s.id).values[row(i)-2]):"";
    const value=i=>row(i)+(s.id?" · "+esc(id(i)):"");
    const text=pairQuery.trim().toLowerCase(),test=i=>String(row(i))===text||id(i).toLowerCase().includes(text);
    const subset=text?rows.filter(x=>pair?test(x.i)||test(x.j):test(x)):rows;
    const size=15,total=subset.length;
    pairPage=Math.max(0,Math.min(pairPage,Math.ceil(total/size)-1));
    const first=pairPage*size,part=subset.slice(first,first+size);
    const pager='<div class="line paging"><b>'+(total?(first+1)+'–'+(first+part.length)+' of '+total+(pair?' pairs':' rows'):'No matching rows')+
        '</b><div>'+btn("prevPairs","Previous","",!first)+' '+btn("nextPairs","Next","",first+size>=total)+'</div></div>';
    const rowTitle=s.id?" row · ID":" row";
    box.innerHTML=pager+(pair?table(["Pair","Treated"+rowTitle,"Score","Control"+rowTitle,"Score","Score gap","Logit gap"],
        part.map(v=>[v.k,value(v.i),fmt(ps[v.i],5),value(v.j),fmt(ps[v.j],5),fmt(v.gap,5),fmt(v.logGap,5)])):
        table([arm(g)+rowTitle,"Propensity score"],part.map(i=>[value(i),fmt(ps[i],5)])));
}
function supportTable(){
    return table(["Group","Minimum score","Maximum score","Above 0.80","Outside other range"],
        [1,0].map(g=>{const u=fit.arms[g];return [arm(g),fmt(u.lo,4),fmt(u.hi,4),u.tail,fit.outside[g]];}));
}
function balanceTable(){
    return table(["Baseline measure","Treated","Control","SMD",afterLabel()+" treated",afterLabel()+" control",afterLabel()+" SMD"],
        fit.design.balance.map(b=>{
            const val=v=>b.binary?pct(v):fmt(v);
            return [esc(b.label),val(b.t0),val(b.c0),fmt(b.smd0,3),val(b.t1),val(b.c1),
                (b.smd1===null||Math.abs(b.smd1)>.1?"<b>"+fmt(b.smd1,3)+" *</b>":fmt(b.smd1,3))];
        }));
}
function scaleNote(){
    return "SMD = treated minus control divided by the original "+(s.target==="ATT"?"treated standard deviation":"pooled standard deviation (equal weight per group)")+". Binary measures use p(1 − p) for variance. An asterisk flags an absolute SMD above 0.10 or an undefined value (—).";
}
function svg(w,h,label,body){
    return '<svg class="chart" xmlns="http://www.w3.org/2000/svg" width="'+w+'" height="'+h+'" viewBox="0 0 '+w+' '+h+'" role="img" aria-label="'+esc(label)+'">'+body+'</svg>';
}
function line(x,y,X,Y,color="#d2dfe7",dash=false){
    return '<line x1="'+x+'" y1="'+y+'" x2="'+X+'" y2="'+Y+'" stroke="'+color+'"'+(dash?' stroke-dasharray="4 4"':'')+'/>';
}
const label=(x,y,t,anchor="start")=>'<text x="'+x+'" y="'+y+'" text-anchor="'+anchor+'" font-size="12" font-family="Segoe UI, sans-serif" fill="#344f60">'+esc(t)+'</text>';
function love(interactive){
    const rows=fit.design.balance,h=rows.length*24+38;
    const max=Math.max(.2,Math.ceil(10*Math.max(...rows.flatMap(b=>[Math.abs(b.smd0),Math.abs(b.smd1)])))/10);
    const x=v=>182+Math.abs(v)*275/max;
    let g=line(182,20,457,20)+line(x(.1),20,x(.1),h-6,"#ba6604",true)+label(182,13,"0","middle")+label(457,13,fmt(max,1),"middle");
    if(x(.1)>211&&x(.1)<424)g+=label(x(.1),13,"0.1","middle");
    for(const [i,b] of rows.entries()){
        const y=35+i*24,u=x(b.smd0),v=x(b.smd1),key=b.label;
        g+='<g'+(interactive?' class="touch" data-point="'+i+'"':'')+'><title>'+esc(key+'   '+fmt(b.smd0,3)+' → '+fmt(b.smd1,3))+'</title>'+
            '<rect x="0" y="'+(y-11)+'" width="520" height="23" fill="'+(interactive&&focusVar===i?"#edf6f6":"transparent")+'"/>'+
            label(3,y+4,key.length>24?key.slice(0,23)+"…":key)+label(514,y+4,fmt(b.smd1==null?null:Math.abs(b.smd1),3),"end");
        if(b.smd1!==null)g+=line(u,y,v,y,"#8ea4b0")+'<circle cx="'+u+'" cy="'+y+'" r="4" fill="white" stroke="#64798c" stroke-width="1.7"/>'+
            '<circle cx="'+v+'" cy="'+y+'" r="4" fill="#006d6a"/>';
        g+='</g>';
    }
    return svg(520,h,"Absolute standardised mean differences before and after "+methodName(),g);
}
// Common bins and axes for the two groups and both sets of weights.
// A histogram displays empty intervals without smoothing across them.
function distributions(values,binary,ps=false){
    const l=ps||binary?0:Math.min(...values),r=ps||binary?1:Math.max(...values);
    const k=binary?2:20,sets=[false,true].map(weighted=>[0,1].map(g=>{
        const bins=Array(k).fill(0);
        values.forEach((v,i)=>{
            if(fit.a[i]!==g)return;
            const j=Math.min(k-1,Math.floor(k*(v-l)/(r-l||1)));
            bins[j]+=weighted?fit.design.w[i]:1;
        });
        const total=sum(bins);
        return bins.map(v=>v/total);
    }));
    const ceiling=Math.ceil(10*Math.max(...sets.flat(2)))/10;
    return sets.map((d,m)=>{
        let g=label(6,15,(m?"After ":"Before ")+methodName());
        const w=318/k,y=q=>136-106*q/ceiling;
        for(const p of [0,.5,1])g+=line(43,y(p*ceiling),361,y(p*ceiling))+label(38,y(p*ceiling)+4,pct(p*ceiling,0),"end");
        for(const [i,v] of (binary?[0,1]:[0,.25,.5,.75,1]).entries())
            g+=label(binary?43+w*(i+.5):43+318*v,157,binary?String(v):fmt(l+v*(r-l),ps?2:1),"middle");
        d.forEach((bins,j)=>{
            bins.forEach((v,i)=>{
                const width=w*.43;
                g+='<rect x="'+(43+w*i+w*.07+j*width)+'" y="'+y(v)+'" height="'+(136-y(v))+'" width="'+width+'" fill="'+(j?"#006d6a":"#3263a8")+'"><title>'+arm(j)+'   '+pct(v)+'</title></rect>';
            });
        });
        return svg(392,166,(m?"After ":"Before ")+methodName()+", proportion within group",g);
    });
}
const key='<div class="legend"><span><i class="dot blue"></i>Control</span><span><i class="dot"></i>Treated</span><span>Percentage of each group</span></div>';
const checksText=()=>fit.flagged.length?(fit.flagged.length===1?"One balance check needs attention.":"There are "+fit.flagged.length+" balance checks to review.")+" Inspect "+fit.worst.label+".":"All displayed absolute SMDs are within 0.10. This does not establish absence of confounding.";
function overlapText(){
    const [c,t]=fit.outside;
    const ranges="In the original sample, "+t+" treated and "+c+" control observations lie outside the other group’s observed score range. ";
    if(matching())return ranges+(fit.details.unmatched[1].length?
        "Compare the matched and unmatched treated people before generalising the result.":"Check the largest distances in Matched pairs.");
    return ranges+(s.target==="ATT"?"Look for treated people with few comparable controls.":"Review thinly represented regions in both groups.");
}
function distributionPanel(){
    const b=fit.design.balance[focusVar],val=v=>b.binary?pct(v):fmt(v);
    return '<section class="panel stack">'+choose("measure","Inspect a baseline measure",fit.design.balance.map((b,i)=>[String(i),b.label]),String(focusVar))+
        table(["","Treated","Control","Difference","SMD"],[0,1].map(i=>{
            const diff=b["diff"+i];return [i?afterLabel():"Original",val(b["t"+i]),val(b["c"+i]),b.binary?fmt(100*diff,1)+" pp":fmt(diff),fmt(b["smd"+i],3)];
        }))+key+'<div class="stack tight">'+distributions(b.values,b.binary).join("")+'</div>'+
        (b.binary?'<small>1 indicates the selected category. Differences are in percentage points (pp).</small>':"")+'</section>';
}
function overview(){
    return '<div class="grid"><section class="panel stack"><h2>Absolute standardised mean differences</h2><div class="legend"><span><i class="ring"></i>Before</span><span><i class="dot"></i>After</span><span>Dashed line at 0.10</span></div>'+
        '<div class="chartWrap">'+love(true)+'</div><small>Select a row to inspect both distributions. A smaller absolute difference indicates closer balance on this measure.</small></section>'+distributionPanel()+'</div>';
}
function warningBlock(){
    const list=fit.design.warnings.slice();
    if(!matching()&&fit.arms.some(a=>a.ess<a.n/2))list.push("Weight concentration reduces the effective sample size to less than half the group size in at least one arm.");
    return list.length?'<div class="caution">'+list.map(esc).join(" ")+'</div>':"";
}
function overlap(){
    const ranked=fit.z.rows.map((row,i)=>[row+2,fit.a[i],fit.design.ps[i],fit.design.w[i]]).sort((a,b)=>b[3]-a[3]).slice(0,10);
    return '<div class="stack"><section class="panel stack"><div class="line"><h2>Propensity score distributions</h2>'+key+'</div>'+
        '<div class="two">'+distributions(fit.design.ps,false,true).join("")+'</div>'+supportTable()+'<small>'+overlapText()+'</small></section>'+
        (matching()?'<section class="panel stack"><h2>Who found a match?</h2>'+matchedFlow()+'<p>'+esc(describeMatch())+'</p></section>':
        '<section class="panel stack"><h2>How much influence do individual observations have?</h2>'+weightTable()+
        '<small>Effective sample size (ESS) measures concentration of weights. Top share is the largest individual weight as a percentage of that group’s total. No rows are removed by weighting.</small>'+
        '<details><summary>Inspect the largest weights by worksheet row</summary>'+
        table(["Worksheet row","Group","Score","Weight"],ranked.map(([row,g,p,w])=>[row,arm(g),fmt(p,5),fmt(w,4)]))+
        '<small>Up to ten rows are shown. The R script produces a table called scores with every analysis row, its fitted probability and its weight.</small></details></section>')+warningBlock()+'</div>';
}
function decisions(){
    const viewed=seenBalance&&seenOverlap;
    const tabs=["Balance plot",matching()?"Overlap &amp; retention":"Overlap &amp; weights","Means &amp; proportions","Compare fits"];
    if(matching())tabs.push("Matched pairs");
    const metrics=matching()?metric("Matched pairs",fit.details.pairs.length)+metric("Treated retained",pct(fit.details.pairs.length/fit.arms[1].n))+
        metric("Unmatched treated",fit.details.unmatched[1].length)+metric("Unused controls",fit.details.unmatched[0].length):
        metric("Complete rows",fit.z.rows.length)+metric("Treated ESS",fmt(fit.arms[1].ess,1))+
        metric("Control ESS",fmt(fit.arms[0].ess,1))+metric("Largest weight",fmt(fit.max));
    return '<div class="stack"><div class="metrics">'+metrics+'</div>'+
        '<div class="line"><div class="tabs">'+tabs.map((t,i)=>
            '<button id="tab'+i+'" data-tab="'+i+'" aria-pressed="'+(tab===i)+'">'+t+'</button>').join("")+'</div>'+btn("revise","Revise model","link")+'</div>'+
        '<div class="'+(fit.flagged.length?"caution":"note")+'">'+esc(checksText())+'</div>'+
        [overview,overlap,()=>'<section class="panel stack"><h2>Group means and percentages</h2><div class="summary">'+balanceTable()+'</div><small>'+scaleNote()+'</small></section>',
            ()=>'<section class="panel stack"><h2>Comparisons within the original sample</h2><p>Fit '+(fit.idx+1)+' is shown. Select an earlier fit to restore it. All use the same baseline variables.</p><div class="summary">'+comparisons(true)+'</div><p>'+
                (historyList.some(v=>v.rule)?'Compare the size of the remaining imbalances and how many people were matched. Different fits may retain different treated people.':'Consider how much the estimates rely on a few heavily weighted people.')+'</p></section>',pairsPanel][tab]()+
        (matching()&&fit.details.pairs.length<2?'<div class="caution">A single pair permits a design report only. Revise the model or caliper to find more pairs.</div>':
            viewed?'<div class="note">You can report the design alone, revise the model or go on to consider the outcome.</div>':"")+'</div>';
}
function regression(){
    return intro("Decide whether to estimate the effect","Review the design before revealing the outcome. You can end the analysis with a design report if the groups are not comparable.")+
        '<div class="grid"><section class="panel stack"><h2>'+esc(population())+'</h2>'+
        (matching()?'<div class="preview">'+esc(title(s.outcome))+' · '+fit.details.pairs.length+' matched pairs</div>'+
            '<p>For each pair subtract the control outcome from the treated outcome. Report the average difference'+
            (binary()?' in the risk of '+esc(s.event)+' (percentage points).':' in the original units.')+'</p>'+matchedFlow()+
            '<small>The 95% paired t interval treats the matched pairs as independent and fixed. It does not include uncertainty in the choice of matches.'+
            (binary()?' For binary outcomes this is an approximation that may be unreliable with few discordant pairs.':'')+'</small>':
            '<div class="preview">'+esc(title(s.outcome)+" ~ "+title(s.exposure))+'</div>'+
            '<p>Compare '+esc(s.treated)+' with '+esc(ref())+" using "+(binary()?"the difference in weighted risks of "+esc(s.event)+" (percentage points).":"the difference in weighted means.")+'</p>'+
            flow(fit.z)+'<small>Weighted regression with an intercept and treatment only. The 95% confidence interval accounts for estimation of the propensity scores and assumes independent observations.</small>')+'</section>'+
        '<div class="stack"><div class="caution">'+esc(checksText())+'<p>'+overlapText()+'</p></div>'+warningBlock()+
        '<div class="panel"><h2>Before you run</h2><p>Credible causal interpretation requires well-defined alternatives, adequate overlap and control of confounding. Measured balance cannot rule out hidden differences.</p>'+
        '<p><b>Run</b> adds the result to your report. <b>Continue in R</b> on that result runs the script immediately.</p>'+
        '<p><b>Edit R script…</b> opens a separate local copy with the analysis data. It waits for you to run it. Edits leave this guide unchanged.</p></div></div></div>';
}
function sendResult(request,message){
    busy=true;note(message,true);
    document.querySelectorAll("nav button,main button,main select,main input,footer button").forEach(b=>b.disabled=true);
    host.postMessage(request);
}
function output(action){
    const includeEffect=action!=="design";
    if(!reviewedSample()||busy||stale||includeEffect&&(!accepted||step!==5||!seenOverlap||!seenBalance))return;
    const {z,design}=fit,spec=specOf(z,includeEffect);
    if(matching())spec.matching={order:s.order,caliper:s.useCaliper?Number(s.caliper):null,pairs:design.matching.pairs};
    if(action==="editScript"){
        sendResult({type:"editScript",spec},"Preparing the editable R script…");
        return;
    }
    let result="";
    if(includeEffect){
        const y=z.rows.map(i=>col(s.outcome).values[i]).map(v=>binary()?Number(coded(v)===s.event):v);
        const e=IPW.effect(design,y);
        const val=v=>binary()?pct(v,2):fmt(v),diff=v=>fmt(binary()?100*v:v);
        const units=binary()?" percentage points":demo()?" US dollars":"";
        result='<h2>'+(matching()?"Paired outcome comparison":"Weighted regression")+'</h2><p>'+esc(title(s.outcome))+(binary()?" · event "+esc(s.event):"")+" by "+esc(title(s.exposure))+
            '. '+population()+'.</p>'+
            table([binary()?"Treated risk":"Treated mean",binary()?"Control risk":"Control mean",binary()?"Risk difference (pp)":"Mean difference","Standard error","95% confidence interval"],
            [[val(e.treated),val(e.control),diff(e.diff),diff(e.se),diff(e.lo)+" to "+diff(e.hi)]])+
            '<p>Estimated difference, treated minus control, '+diff(e.diff)+units+'. '+(e.lo<=0&&e.hi>=0?"The interval includes zero. ":"")+
            (matching()?'The estimate is the mean within-pair difference. The 95% paired t interval ('+(fit.details.pairs.length-1)+' degrees of freedom) assumes independent pairs and is conditional on the selected matches.'+
                (binary()?' There were '+e.nDiscordant+' discordant pairs. The risk difference and its standard error are in percentage points. With few discordant pairs the interval may be unreliable.':''):
                'The weighted regression uses an intercept and treatment alone. The normal interval uses a joint HC0 sandwich standard error accounting for estimation of the logistic treatment model.')+'</p>';
    }
    const refs=design.references.map(v=>esc(v.name+" = "+v.level)).join(", ");
    const knots=design.knots.map(v=>esc(v.name)+" at "+v.values.map(x=>fmt(x)).join(" and ")).join(", ");
    const html='<h1>Propensity Scores and Regression</h1><p>'+(matching()?"Propensity score matching":includeEffect?"Propensity score weighting and regression":"Propensity score weighting")+(includeEffect?"":" · Design review only · outcome effect withheld")+
        ' · '+esc(data.book)+' · '+esc(data.sheet)+'</p>'+
        (s.plan.trim()?'<p>'+esc(s.plan.trim())+'</p>':"")+'<p>'+esc(title(s.exposure))+' (treated '+esc(s.treated)+', control '+esc(ref())+'). '+population()+'.</p>'+
        '<p><strong>'+esc(checksText())+'</strong> '+overlapText()+'</p>'+warningBlock()+result+
        '<h2>Study sample</h2>'+flow(z)+'<p>One independent observation per row. Complete cases across selected columns, including the outcome and any identifier. Empty cells and asterisks (*) are missing values. Entirely blank rows are ignored.</p>'+
        '<p>Worksheet columns used for treatment and outcome were '+esc(s.exposure)+' and '+esc(s.outcome)+'. Baseline columns were '+esc(s.vars.map(v=>v.letter).join(", "))+'. '+(s.id?'The identifier in '+esc(s.id)+' was checked for repeated values.':'No identifier was supplied.')+'</p>'+
        (z.drops.length?missingTable(z):"")+
        '<h2>Propensity score model</h2><p>Logistic regression, '+design.parameters+' coefficients including intercept. '+esc(formula())+'</p>'+
        (refs?'<p>Reference categories include '+refs+'.</p>':"")+(knots?'<p>Interior spline knots for '+knots+'.</p>':"")+
        (matching()?'<h2>Matched pairs</h2><p>'+esc(describeMatch())+'</p>'+matchedFlow():
        '<p>'+weights().replace(/<\/?p>/g," ")+'</p>'+weightTable()+'<p>Effective n is the squared sum of weights divided by their sum of squares. Top share is the largest individual contribution to that group’s total weight.</p>')+
        '<h2>Overlap</h2>'+supportTable()+'<p>Propensity scores by group. Blue bars represent controls and green bars represent treated observations. The vertical axis shows percentages within groups.</p>'+
        distributions(design.ps,false,true).join("")+
        '<h2>Baseline balance</h2><p>Absolute standardised mean differences before (open) and after (filled) '+methodName()+'. The dashed line marks 0.10.</p>'+love(false)+
        balanceTable()+'<p>'+scaleNote()+'</p>'+
        (historyList.length>1?'<h2>Model comparisons</h2><p>Selected fit '+(fit.idx+1)+'.</p>'+comparisons(true,true):"")+
        '<h2>Interpretation</h2><p>A causal interpretation requires well-defined alternatives, adequate overlap and no unmeasured confounding. Review the timing of measurements and exclusions. Uncertainty from trying different designs is not included.</p>'+
        (demo()?'<p>Teaching data from the LaLonde job training example in MatchIt. The comparison group is observational.</p>':"");
    sendResult({type:"report",html,spec},"Preparing the StatsDirect report…");
}
function go(n){
    if(n>=4&&!reviewedSample())throw Error("Review the study sample before continuing.");
    step=n;draw();$("main").focus({preventScroll:true});
}
// A table that is wider than its panel can be reached and scrolled by keyboard. Edge sees to this by itself; WebKit needs a tabindex.
// The observer also sees a table that comes into view when a folded section is opened.
const wideTables=new ResizeObserver(entries=>{
    for(const {target:box} of entries)
        if(box.scrollWidth>box.clientWidth){
            box.tabIndex=0;box.setAttribute("role","region");box.setAttribute("aria-label","Wide table");
        }else for(const name of ["tabindex","role","aria-label"])box.removeAttribute(name);
});
function draw(keep=false){
    const active=document.activeElement?.id,top=$("main").scrollTop;
    note(step===0?baselineHeadingProblem():"");
    steps[5]=finalStep();
    $(".local").textContent=s.method?"Propensity score "+methodName():"Step "+(step+1)+" of "+steps.length;
    $("nav").innerHTML=steps.map((t,i)=>'<button data-step="'+i+'"'+(i===step?' aria-current="step"':"")+(i>step&&!(reviewedSample()&&i<=4)?" disabled":"")+'><span>'+(i+1)+'</span>'+t+'</button>').join("");
    $("main").innerHTML='<div class="wrap">'+[variables,coding,study,model,decisions,regression][step]()+'</div>';
    pool();renderPairs();
    // Keep wide tables within their panel. Report HTML is generated separately.
    wideTables.disconnect();
    for(const table of document.querySelectorAll("main :not(.summary) > table")){
        const box=document.createElement("div");
        box.className="tableScroll";
        table.replaceWith(box);box.append(table);wideTables.observe(box);
    }
    const reviewing=step===4 && seenOverlap && seenBalance;
    const singlePair=reviewing&&matching()&&fit.details.pairs.length<2;
    $("#tools").innerHTML=btn("helpBtn","Help","link")+btn("close","Close","link")+
        (step>=4?btn("design","Design report"):"");
    $("#action").innerHTML=(reviewing&&!singlePair?check("accept","I have reviewed balance and overlap",accepted):"")+
        (step?btn("back","Back"):"")+
        (step===5?btn("editScript","Edit R script…"):"")+
        (singlePair?btn("adjust","Revise matching","primary"):step===5?btn("run","Run","primary"):btn("next",["Next","Next","Next",matching()?"Match participants":"Fit propensity scores",reviewing?finalStep():"Review overlap"][step],"primary",reviewing&&!accepted));
    $("main").scrollTop=keep?top:0;
    if(keep&&active)document.getElementById(active)?.focus({preventScroll:true});
}
function reviewTab(index){
    tab=index;if(tab===1)seenOverlap=true;
    draw();$("#tab"+tab).focus();
}
function next(){
    if(step===0){
        const error=variableProblem();if(error)throw Error(error);
        go(1);
    }else if(step===1){
        const error=codingProblem();if(error)throw Error(error);
        go(2);
    }else if(step===2){
        const z=sample();if(z.error)throw Error(z.error);
        if(z.drops.length&&!exclusionsOK)throw Error("Review and confirm the excluded rows before continuing.");
        const error=problem();if(error)throw Error(error);
        go(3);
    }else if(step===3)estimate();
    else if(step===4){
        if(!seenOverlap)reviewTab(1);
        else if(accepted)go(5);
    }
}
function help(){host.postMessage({type:"help"});}
function attempt(action){
    try{action();}catch(err){note(err.message||"Check the selected worksheet data.");}
}
document.addEventListener("keydown",e=>{
    if(e.key==="F1"){e.preventDefault();help();}
});
document.addEventListener("input",e=>{
    if(e.target.id==="plan")s.plan=e.target.value;
    if(e.target.id==="search"){search=e.target.value;pool();}
    if(e.target.id==="pairQuery"){pairQuery=e.target.value;pairPage=0;renderPairs();}
    if(e.target.id==="caliper"){
        s.caliper=e.target.value;invalidate(true);note("");
        const later=document.querySelector('[data-step="4"]');if(later)later.disabled=true;
    }
});
document.addEventListener("change",e=>attempt(()=>{
    const {id,name,value,checked}=e.target;
    if(["plan","search","caliper","pairQuery"].includes(id)||busy||stale)return;
    if(name==="method"){
        const sameTarget=s.target==="ATT";
        s.method=value;if(matching()&&!sameTarget)s.target="";
        const approved=exclusionsOK;
        invalidate(sameTarget);exclusionsOK=approved;draw(true);return;
    }
    if(id==="confirmStudy"){s.confirmStudy=checked;invalidate(true);draw(true);return;}
    if(name==="limit"){s.useCaliper=id==="useCaliper";invalidate(true);draw(true);return;}
    if(id==="pairOrder"){pairOrder=value;pairPage=0;pairQuery="";draw(true);return;}
    if(id==="accept"){accepted=checked;$("#next").disabled=!accepted;return;}
    if(id==="exclusions"){
        exclusionsOK=checked;
        if(!checked){invalidate();draw(true);}else note("");
        return;
    }
    if(id==="measure"){focusVar=Number(value);draw(true);return;}
    if(id.startsWith("term")||id.startsWith("type")){
        s.vars.find(v=>v.letter===id.slice(4)).kind=value;
    }else if(name==="target"){
        const approved=exclusionsOK;
        s.target=value;invalidate();exclusionsOK=approved;draw(true);return;
    }else if(Object.hasOwn(s,id)){
        s[id]=value;
        if(id==="scale")s.event="";
    }else return;
    if(step===1)s.confirmStudy=false;
    invalidate(step===3);draw(true);
}));
document.addEventListener("click",e=>attempt(()=>{
    const b=e.target.closest("button,[data-point]");if(!b||b.disabled)return;
    const d=b.dataset;
    if(d.role&&!busy&&!stale){
        const y=$("#pool").scrollTop;
        role=d.role;draw(true);$("#pool").scrollTop=y;
        document.querySelector('[data-role="'+role+'"]').focus({preventScroll:true});return;
    }
    if(d.do==="helpBtn"){help();return;}
    if(busy)return;
    if(d.do==="close"){host.postMessage({type:"close"});return;}
    if(stale){
        if(d.do==="reload"&&!reloading){
            reloading=true;b.disabled=true;note("Reloading worksheet…",true);host.postMessage({type:"load"});
        }
        return;
    }
    if(d.do==="prevPairs"||d.do==="nextPairs"){pairPage+=d.do==="prevPairs"?-1:1;renderPairs();return;}
    if(d.step!==undefined){if(+d.step!==step)go(+d.step);return;}
    if(d.tab!==undefined){reviewTab(Number(d.tab));return;}
    if(d.point!==undefined){focusVar=Number(d.point);draw(true);return;}
    if(d.recall!==undefined){
        const h=historyList[+d.recall];if(!h)return;
        s.method=h.rule?"match":"weight";
        if(h.rule){s.order=h.rule.order;s.useCaliper=h.rule.caliper!==null;s.caliper=String(h.rule.caliper??"");}
        s.vars.forEach((v,i)=>v.kind=h.kinds[i]);s.left=h.left;s.right=h.right;
        invalidate(true);estimate();return;
    }
    if(d.column){assign(role,[d.column]);return;}
    if(d.remove){removeColumn(d.remove);return;}
    switch(d.do){
        case "pick":
        case "useSelection":
            requestRole=role;busy=true;
            $("#pick").disabled=$("#useSelection").disabled=true;
            host.postMessage(d.do==="pick"?{type:"pick",role}:{type:"selection"});
            break;
        case "detect":
            for(const v of s.vars){
                if(!v.kind)v.kind=col(v.letter).isNumeric&&levels(v.letter).length>2?"continuous":"factor";
            }
            s.confirmStudy=false;invalidate();draw(true);
            note("Check each suggested type. Numeric codes can represent categories.",true);break;
        case "allLinear":
            for(const v of s.vars)if(v.kind!=="factor")v.kind="linear";
            invalidate(true);draw(true);break;
        case "next":next();break;
        case "back":go(step-1);break;
        case "adjust":case "revise":go(3);break;
        case "design":case "editScript":case "run":output(d.do);break;
    }
}));
host.addEventListener("message",e=>attempt(()=>receive(e.data)));
host.postMessage({type:"load"});
})();
