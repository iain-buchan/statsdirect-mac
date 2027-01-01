import Cocoa

struct FormContractTests {
    @MainActor static func run(_ v: Viewer) async throws {
        let defaults=UserDefaults.standard.object(forKey:"analysisDefaults")
        defer {UserDefaults.standard.set(defaults,forKey:"analysisDefaults")}
        UserDefaults.standard.removeObject(forKey:"analysisDefaults")
        let grid=v.newDocument(kind:"grid",title:"Form contract fixture",url:v.root.appendingPathComponent("Grid/index.html"))
        defer {v.remove(grid)}
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(grid,"({ok:!!window.statsDirectGrid})"))?["ok"] as? Bool == true}

        func load(_ data:String) async throws {
            _=try await BetaFeedbackTests.asyncJavaScript(grid,"window.formWorkbookBeforeLoad=statsDirectGrid;const columns="+data+";await statsDirectGrid.loadWorkbook({name:'Form fixture',sheets:[{name:'Data',columns:columns.length,rows:columns[0].length,headerRow:false,cells:columns.flatMap((values,col)=>values.map((text,row)=>({col,row,text:String(text),kind:'number'})))}]});return {ok:true};")
            // Workbook loading schedules a React render, after which the grid publishes statsDirectGrid anew. Select All
            // takes the extent of the worksheet its commands were published for, so one sent before that render selects
            // the previous worksheet's extent and is never corrected. Wait for the new commands before selecting, as a
            // user does after seeing the worksheet. (The column count alone is read from the workbook and is right before
            // the render; hosted CI lost that race in runs 47285360016 and 47635771836.)
            try await ProviderLearningTests.wait {(try? await v.learningJavaScript(grid,"({ok:statsDirectGrid!==window.formWorkbookBeforeLoad&&statsDirectGrid.analysisSource().columns.length===("+data+").length})"))?["ok"] as? Bool == true}
            _=try await v.learningJavaScript(grid,"({ok:statsDirectGrid.editCommand('selectAll','')})")
            try await ProviderLearningTests.wait {(try? await v.learningJavaScript(grid,"({ok:statsDirectGrid.analysisSource().range?.last===("+data+")[0].length&&statsDirectGrid.analysisSource().selection.length===("+data+").length})"))?["ok"] as? Bool == true}
        }
        func open(_ operation:String) async throws -> Document {
            let d=v.newDocument(kind:"operation",title:operation+" form fixture",url:v.root.appendingPathComponent("Grid/operation.html"))
            d.operationSourceID=grid.id
            try await ProviderLearningTests.wait {d.operationReady && d.operationSourceSnapshot != nil}
            _=try await v.learningJavaScript(d,"(()=>{const update=statsDirectOperation.update;statsDirectOperation.update=s=>{window.formState=s;update(s);};return {ok:true};})()")
            d.operationName=operation;v.startOperation(d)
            try await ProviderLearningTests.wait {(try? await v.learningJavaScript(d,"({ok:window.formState?.state==='input'&&!!document.querySelector('form')})"))?["ok"] as? Bool == true}
            return d
        }
        func submit(_ d:Document) async throws {
            _=try await v.learningJavaScript(d,"({ok:(document.querySelector('form').requestSubmit(),true)})")
        }
        func check(_ d:Document,_ predicate:String,_ message:String) async throws {
            let result=try await v.learningJavaScript(d,"({ok:("+predicate+"),text:document.body.innerText})")
            guard result["ok"] as? Bool == true else {throw ChatGPTTutor.Failure(message:message+": "+String(describing:result))}
        }
        try await load("[[1,2,3,4],[3,4,5,6],[6,7,8,9]]")
        // Reliability audit C3: Cancel before the engine has registered the job waits for Start's answer, as Close does; the job is
        // then cancelled and released, and Close afterwards closes the form at once.
        let early=v.newDocument(kind:"operation",title:"Cancel before start fixture",url:v.root.appendingPathComponent("Grid/operation.html"))
        early.operationSourceID=grid.id
        try await ProviderLearningTests.wait {early.operationReady && early.operationSourceSnapshot != nil}
        early.operationName="TPaired";v.startOperation(early)
        let queued=early.operationStarting && early.analysisJobID != nil
        v.cancelOperation(early)
        try await ProviderLearningTests.wait {early.analysisJobID == nil && !early.operationStarting}
        guard queued && early.analysisCancelled && early.completedJobID == nil else {throw ChatGPTTutor.Failure(message:"reliability audit C3: a cancel before the engine registered the job did not end the run")}
        v.closeDocument(early)
        guard !v.documents.contains(where:{$0 === early}) else {throw ChatGPTTutor.Failure(message:"reliability audit C3: Close after a cancelled start did not close the form")}
        print("PASS: reliability audit C3: Cancel before the engine has registered the job waits for Start's answer, then cancels and releases it, and Close then closes the form at once");fflush(stdout)
        let cuzick=try await open("Cuzick")
        defer {v.remove(cuzick)}
        do {
            try await ProviderLearningTests.wait {(try? await v.learningJavaScript(cuzick,"({ok:formState.prompt?.fields?.some(p=>p.name==='scores')&&!!document.querySelector('.grid-tools')&&!!document.querySelector('[aria-label=\"Selected data cell\"]')?.value})"))?["ok"] as? Bool == true}
        } catch {
            print("Cuzick native form diagnostic:",try await v.learningJavaScript(cuzick,"({state:formState,text:document.body.innerText,inputs:statsDirectOperation.tutorSnapshot()})"));fflush(stdout)
            throw error
        }
        try await check(cuzick,"document.querySelector('.grid-tools').textContent.includes('3 rows × 1 columns')&&JSON.stringify(statsDirectOperation.tutorSnapshot().inputs[0].value.columns[0].values)==='[\"1\",\"2\",\"3\"]'","Engine-prepared Cuzick scores must replace the selected worksheet data")
        // Edit the actual React-controlled cell, submit it, and check the rejected value survives.
        _=try await v.learningJavaScript(cuzick,"(()=>{const input=document.querySelector('[aria-label=\"Selected data cell\"]');Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(input,'-1');input.dispatchEvent(new Event('input',{bubbles:true}));return {ok:true};})()")
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(cuzick,"({ok:statsDirectOperation.tutorSnapshot().inputs[0]?.value?.columns[0].values[0]==='-1'})"))?["ok"] as? Bool == true}
        try await submit(cuzick)
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(cuzick,"({ok:!!formState.prompt?.error&&document.querySelector('[aria-label=\"Selected data cell\"]')?.value==='-1'})"))?["ok"] as? Bool == true}
        _=try await v.learningJavaScript(cuzick,#"({ok:(statsDirectOperation.pasteText('1\n2\n4'),true)})"#)
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(cuzick,"({ok:JSON.stringify(statsDirectOperation.tutorSnapshot().inputs[0]?.value?.columns[0].values)==='[\"1\",\"2\",\"4\"]'})"))?["ok"] as? Bool == true}
        try await submit(cuzick)
        try await ProviderLearningTests.wait {cuzick.completedJobID != nil}
        try await check(cuzick,"JSON.stringify(formState.history.find(h=>h.name==='data').value.columns.map(c=>c.values.map(Number)))==='[[1,2,3,4],[3,4,5,6],[6,7,8,9]]'","Selected measurement columns must reach Cuzick automatically before its scores form")
        try await check(cuzick,"formState.state==='complete'&&JSON.stringify(formState.history.find(h=>h.name==='scores').value.columns[0].values.map(Number))==='[1,2,4]'","Custom scores must reach the calculation engine")
        print("PASS: native Cuzick scores render as 1/2/3 despite a selected worksheet; edits survive rejection; corrected 1/2/4 scores reach the engine")

        try await load("[[20,10,15,10],[10,20,10,25]]")
        for operation in ["ChiWoolfScreen","MantelHaenszelScreen"] {
            let d=try await open(operation)
            defer {v.remove(d)}
            try await ProviderLearningTests.wait {(try? await v.learningJavaScript(d,"({ok:!!document.querySelector('.grid-tools')&&document.querySelector('[aria-label=\"Selected data cell\"]')?.value==='20'})"))?["ok"] as? Bool == true}
            try await check(d,"!document.querySelector('.column-chooser')&&JSON.stringify(statsDirectOperation.tutorSnapshot().inputs[0].value.columns.map(c=>c.values))==='[[\"20\",\"10\",\"15\",\"10\"],[\"10\",\"20\",\"10\",\"25\"]]'",operation+" must open an embedded table with the highlighted worksheet values")
        }
        print("PASS: native Woolf and Mantel–Haenszel open embedded tables and copy the selected strata without extra clicks")

        // A refused worksheet answer must come back as the same worksheet columns and rows, to be corrected there. The signed
        // 1.1.19 candidate showed it as entered values instead: Continue then sent the refused predictors again without their
        // worksheet rows, the engine could go only by their count, and the regression ran on predictors one row below the
        // outcome (operation-data.mjs refusedWorksheetAnswer). Nothing is selected in the worksheet here, so that no step is
        // answered from the selection by itself.
        _=try await BetaFeedbackTests.asyncJavaScript(grid,"window.formWorkbookBeforeLoad=statsDirectGrid;const columns=[[3,7,12,5,8,14,9,11],[1.5,2.5,3.5,4.5,5.5,6.5,7.5,8.5],[4,1,6,2,9,3,7,5]];await statsDirectGrid.loadWorkbook({name:'Row fixture',sheets:[{name:'Rows',columns:3,rows:8,headerRow:false,cells:columns.flatMap((values,col)=>values.map((text,row)=>({col,row,text:String(text),kind:'number'})))}]});return {ok:true};")
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(grid,"({ok:statsDirectGrid!==window.formWorkbookBeforeLoad&&statsDirectGrid.analysisSource().columns.length===3&&statsDirectGrid.analysisSource().selection.length===0})"))?["ok"] as? Bool == true}
        // These two runs exercise the row controls on the form. Leave the automatic
        // worksheet picker the same way a user would before operating those controls.
        func backToForm(_ form:Document) async throws {
            try await ProviderLearningTests.wait {
                guard v.active === grid, grid.worksheetRangePick?.formID == form.id else { return false }
                return try await v.learningJavaScript(grid,"(()=>{const back=[...document.querySelectorAll('.range-picker button')].find(b=>b.textContent==='Back to form');back?.click();return {ok:!!back};})()")["ok"] as? Bool == true
            }
            try await ProviderLearningTests.wait {v.active === form && grid.worksheetRangePick == nil}
        }
        let regression=try await open("MultipleLinearRegression")
        defer {v.remove(regression)}
        // The step now asked, once the form shows it (the page marks the step it has drawn with its token).
        func asked(after previous:String) async throws -> [String:Any] {
            var step:[String:Any]=[:]
            try await ProviderLearningTests.wait {
                step=(try? await v.learningJavaScript(regression,"({ok:formState.state==='input'&&String(formState.token)!=='\(previous)'&&document.querySelector('main')?.dataset.operationToken===String(formState.token)&&!!document.querySelector('form fieldset:not([disabled])'),token:String(formState.token),name:formState.prompt?.name??'',error:formState.prompt?.error??''})")) ?? [:]
                return step["ok"] as? Bool == true
            }
            return step
        }
        func choose(_ columns:[Int],_ first:Int,_ last:Int) async throws {
            _=try await v.learningJavaScript(regression,"(()=>{const boxes=document.querySelectorAll('.column-chooser input[type=checkbox]');\(columns).forEach(i=>boxes[i].click());return {ok:true};})()")
            try await ProviderLearningTests.wait {(try? await v.learningJavaScript(regression,"({ok:JSON.stringify(Array.from(document.querySelectorAll('.column-chooser input[type=checkbox]')).flatMap((box,i)=>box.checked?[i]:[]))==='\(columns.sorted())'.replaceAll(' ','')})"))?["ok"] as? Bool == true}
            try await rows(first,last)
        }
        func rows(_ first:Int,_ last:Int) async throws {
            _=try await v.learningJavaScript(regression,"(()=>{const inputs=document.querySelectorAll('.row-range input'),set=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;[\(first),\(last)].forEach((value,i)=>{set.call(inputs[i],String(value));inputs[i].dispatchEvent(new Event('input',{bubbles:true}));});return {ok:true};})()")
            try await ProviderLearningTests.wait {(try? await v.learningJavaScript(regression,"({ok:document.querySelectorAll('.row-range input')[0].value==='\(first)'&&document.querySelectorAll('.row-range input')[1].value==='\(last)'})"))?["ok"] as? Bool == true}
        }
        // What the predictors step shows: the worksheet choice, with its columns in order and its rows, and no entry table.
        let shown="({sheet:document.querySelector('.data-input .switch button')?.className==='chosen',table:!!document.querySelector('.grid-tools'),order:Array.from(document.querySelectorAll('.column-chooser label')).map(l=>l.querySelector('b')?.textContent??'').join(','),first:document.querySelectorAll('.row-range input')[0]?.value??'',last:document.querySelectorAll('.row-range input')[1]?.value??'',error:document.querySelector('.prompt-body .error')?.textContent??''})"
        let lower="Error: column B provides data from rows 2 to 8. Each predictor column must provide data from rows 1 to 7.\r\n\r\nSelect matching row ranges, checking their first and last rows and any blank or hidden rows."
        func refusedAndRestored(_ step:[String:Any],_ label:String) async throws {
            let state=try await v.learningJavaScript(regression,shown)
            guard step["name"] as? String=="predictors",step["error"] as? String==lower,(state["error"] as? String ?? "").contains("column B provides data from rows 2 to 8"),state["sheet"] as? Bool==true,state["table"] as? Bool==false,
                  state["first"] as? String=="2",state["last"] as? String=="8",state["order"] as? String==",1,2" else {
                throw ChatGPTTutor.Failure(message:"\(label): the predictors one row lower must be refused and shown again as worksheet columns B and C, rows 2 to 8: \(step) \(state)")
            }
        }
        var step=try await asked(after:"")
        for _ in 0..<12 where step["name"] as? String != "predictors" {
            if step["name"] as? String=="outcome" {
                try await backToForm(regression)
                try await choose([0],1,7)
            }
            try await submit(regression)
            step=try await asked(after:step["token"] as! String)
        }
        try await choose([1,2],2,8)
        try await submit(regression)
        step=try await asked(after:step["token"] as! String)
        try await refusedAndRestored(step,"First Continue")
        // Continue again with nothing changed: the same worksheet rows are sent, so the engine refuses them again.
        try await submit(regression)
        step=try await asked(after:step["token"] as! String)
        try await refusedAndRestored(step,"Second Continue, unchanged")
        guard regression.completedJobID==nil else {throw ChatGPTTutor.Failure(message:"A regression ran on predictors one row below the outcome")}
        // Enter / paste data after a refusal starts from an empty table: the refused values are not carried over.
        _=try await v.learningJavaScript(regression,"({ok:(document.querySelectorAll('.data-input .switch button')[1].click(),true)})")
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(regression,"({ok:!!document.querySelector('.grid-tools')})"))?["ok"] as? Bool == true}
        try await check(regression,"document.querySelector('[aria-label=\"Selected data cell\"]')?.value===''&&statsDirectOperation.tutorSnapshot().inputs.every(i=>!!i.error||!(i.value?.columns??[]).some(c=>(c.values??[]).some(x=>String(x??'')!=='')))","The entry table after a refused worksheet answer must be empty")
        _=try await v.learningJavaScript(regression,"({ok:(document.querySelectorAll('.data-input .switch button')[0].click(),true)})")
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(regression,"({ok:!!document.querySelector('.column-chooser')&&document.querySelectorAll('.row-range input')[0]?.value==='2'})"))?["ok"] as? Bool == true}
        // Corrected rows are accepted, and the run goes on to its result with the worksheet rows of both selections.
        try await rows(1,7)
        try await submit(regression)
        for _ in 0..<12 where regression.completedJobID==nil {
            var next:[String:Any]=[:]
            try await ProviderLearningTests.wait {
                if regression.completedJobID != nil { return true }
                next=(try? await v.learningJavaScript(regression,"({ok:formState.state==='input'&&String(formState.token)!=='\(step["token"] as! String)'&&document.querySelector('main')?.dataset.operationToken===String(formState.token)&&!!document.querySelector('form fieldset:not([disabled])'),token:String(formState.token),name:formState.prompt?.name??'',error:formState.prompt?.error??''})")) ?? [:]
                return next["ok"] as? Bool == true
            }
            if regression.completedJobID != nil { break }
            guard (next["error"] as? String ?? "").isEmpty else {throw ChatGPTTutor.Failure(message:"The corrected predictors were refused: \(next)")}
            step=next
            try await submit(regression)
        }
        try await ProviderLearningTests.wait {regression.completedJobID != nil}
        try await check(regression,"formState.state==='complete'&&JSON.stringify(['outcome','predictors'].map(name=>{const r=formState.history.find(h=>h.name===name).value.range;return [r.columns,r.firstRow,r.lastRow];}))==='[[[0],1,7],[[1,2],1,7]]'","The corrected regression must record worksheet rows 1 to 7 for the outcome and both predictors")
        print("PASS: native multiple regression shows refused predictors again as their worksheet columns and rows; Continue unchanged is refused again; the entry table starts empty; corrected rows run")

        // The rows offered for a matched selection are those of the selection it is matched to (operation-data.mjs worksheetRows,
        // with the prompt's matchedRows): no others are accepted. Until 1.1.20 the form offered as many rows from the first data
        // row, so rows 1 to 7 here for predictors matched to an outcome read from rows 2 to 8, which Continue then had refused.
        let offered=try await open("MultipleLinearRegression")
        defer {v.remove(offered)}
        func offeredStep(after previous:String) async throws -> [String:Any] {
            var asked:[String:Any]=[:]
            try await ProviderLearningTests.wait {
                asked=(try? await v.learningJavaScript(offered,"({ok:formState.state==='input'&&String(formState.token)!=='\(previous)'&&document.querySelector('main')?.dataset.operationToken===String(formState.token)&&!!document.querySelector('form fieldset:not([disabled])'),token:String(formState.token),name:formState.prompt?.name??'',error:formState.prompt?.error??''})")) ?? [:]
                return asked["ok"] as? Bool == true
            }
            return asked
        }
        func tick(_ columns:[Int]) async throws {
            _=try await v.learningJavaScript(offered,"(()=>{const boxes=document.querySelectorAll('.column-chooser input[type=checkbox]');\(columns).forEach(i=>boxes[i].click());return {ok:true};})()")
            try await ProviderLearningTests.wait {(try? await v.learningJavaScript(offered,"({ok:JSON.stringify(Array.from(document.querySelectorAll('.column-chooser input[type=checkbox]')).flatMap((box,i)=>box.checked?[i]:[]))==='\(columns.sorted())'.replaceAll(' ','')})"))?["ok"] as? Bool == true}
        }
        var offer=try await offeredStep(after:"")
        for _ in 0..<12 where offer["name"] as? String != "predictors" {
            if offer["name"] as? String=="outcome" {
                try await backToForm(offered)
                try await tick([0])
                _=try await v.learningJavaScript(offered,"(()=>{const inputs=document.querySelectorAll('.row-range input'),set=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;[2,8].forEach((value,i)=>{set.call(inputs[i],String(value));inputs[i].dispatchEvent(new Event('input',{bubbles:true}));});return {ok:true};})()")
                try await ProviderLearningTests.wait {(try? await v.learningJavaScript(offered,"({ok:document.querySelectorAll('.row-range input')[0].value==='2'&&document.querySelectorAll('.row-range input')[1].value==='8'})"))?["ok"] as? Bool == true}
            }
            try await submit(offered)
            offer=try await offeredStep(after:offer["token"] as! String)
        }
        try await check(offered,"formState.prompt.length===7&&formState.prompt.matchedRows?.first===2&&formState.prompt.matchedRows?.last===8&&document.querySelectorAll('.row-range input')[0]?.value==='2'&&document.querySelectorAll('.row-range input')[1]?.value==='8'&&[...document.querySelectorAll('.data-input p.hint')].some(p=>p.textContent.startsWith('The row range is that of the earlier selection, which this one is matched to row by row.'))","The predictors step after an outcome in rows 2 to 8 must offer rows 2 to 8 and say whose rows they are")
        // The rows are left as offered: only the columns are chosen.
        try await tick([1,2])
        try await check(offered,"document.querySelectorAll('.row-range input')[0]?.value==='2'&&document.querySelectorAll('.row-range input')[1]?.value==='8'","Choosing the predictor columns must leave the offered rows 2 to 8")
        try await submit(offered)
        for _ in 0..<12 where offered.completedJobID==nil {
            var next:[String:Any]=[:]
            try await ProviderLearningTests.wait {
                if offered.completedJobID != nil { return true }
                next=(try? await v.learningJavaScript(offered,"({ok:formState.state==='input'&&String(formState.token)!=='\(offer["token"] as! String)'&&document.querySelector('main')?.dataset.operationToken===String(formState.token)&&!!document.querySelector('form fieldset:not([disabled])'),token:String(formState.token),name:formState.prompt?.name??'',error:formState.prompt?.error??''})")) ?? [:]
                return next["ok"] as? Bool == true
            }
            if offered.completedJobID != nil { break }
            guard (next["error"] as? String ?? "").isEmpty else {throw ChatGPTTutor.Failure(message:"The predictors in the rows offered were refused: \(next)")}
            offer=next
            try await submit(offered)
        }
        try await ProviderLearningTests.wait {offered.completedJobID != nil}
        try await check(offered,"formState.state==='complete'&&JSON.stringify(['outcome','predictors'].map(name=>{const r=formState.history.find(h=>h.name===name).value.range;return [r.columns,r.firstRow,r.lastRow];}))==='[[[0],2,8],[[1,2],2,8]]'","The regression with the offered rows must record worksheet rows 2 to 8 for the outcome and both predictors")
        print("PASS: native multiple regression offers the outcome's rows 2 to 8 for the predictors and runs with them unchanged")
    }
}
