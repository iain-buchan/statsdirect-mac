import Cocoa

struct GroupIdentifierTests {
    @MainActor static func run(_ v: Viewer) async throws {
        let defaults=UserDefaults.standard.object(forKey:"analysisDefaults")
        defer {UserDefaults.standard.set(defaults,forKey:"analysisDefaults")}
        // Open long-layout tests with the saved group-identifier choice so highlighted
        // columns are not automatically accepted as separate groups.
        UserDefaults.standard.set(["selectGroupsByIdentifier":true],forKey:"analysisDefaults")
        let grid=v.newDocument(kind:"grid",title:"Group identifier fixture",url:v.root.appendingPathComponent("Grid/index.html"))
        defer {v.remove(grid)}
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(grid,"({ok:!!window.statsDirectGrid})"))?["ok"] as? Bool == true}
        _=try await BetaFeedbackTests.asyncJavaScript(grid,"window.groupWorkbookBeforeLoad=statsDirectGrid;await statsDirectGrid.loadWorkbook({name:'Long data',sheets:[{name:'Groups',columns:2,rows:12,headerRow:false,cells:Array.from({length:12},(_,r)=>[{col:0,row:r,text:String(r+1),kind:'number'},{col:1,row:r,text:r>=1&&r<=4?'A':'B',kind:'text'}]).flat()}]});return {ok:true};")
        // The grid publishes statsDirectGrid anew after the render that follows a load, and Select All takes the extent of
        // the worksheet its commands were published for. Wait for the new commands before selecting, as a user does after
        // seeing the worksheet (see form-contract-driver.swift).
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(grid,"({ok:statsDirectGrid!==window.groupWorkbookBeforeLoad})"))?["ok"] as? Bool == true}
        _=try await v.learningJavaScript(grid,"({ok:statsDirectGrid.editCommand('selectAll','')})")
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(grid,"({ok:statsDirectGrid.analysisSource().range?.last===12})"))?["ok"] as? Bool == true}

        func open(_ operation:String, preselected:Bool=false) async throws -> Document {
            let d=v.newDocument(kind:"operation",title:operation+" grouping fixture",url:v.root.appendingPathComponent("Grid/operation.html"))
            d.operationSourceID=grid.id
            try await ProviderLearningTests.wait {d.operationReady && d.operationSourceSnapshot != nil}
            _=try await v.learningJavaScript(d,"(()=>{const update=statsDirectOperation.update;statsDirectOperation.update=s=>{window.groupState=s;update(s);};return {ok:true};})()")
            d.operationName=operation;v.startOperation(d)
            try await ProviderLearningTests.wait {(try? await v.learningJavaScript(d,"({ok:window.groupState?.prompt?.kind==='grid'&&!!document.querySelector('.layout-switch')})"))?["ok"] as? Bool == true}
            _=try await v.learningJavaScript(d,"({ok:(Array.from(document.querySelectorAll('.layout-switch button')).find(b=>b.textContent.includes('identified')).click(),true)})")
            if preselected {
                try await ProviderLearningTests.wait {(try? await v.learningJavaScript(d,"({ok:document.querySelectorAll('.worksheet-slice legend').length===2})"))?["ok"] as? Bool == true}
                return d
            }
            try await ProviderLearningTests.wait {(try? await v.learningJavaScript(d,"({ok:document.querySelectorAll('.roles fieldset').length===2})"))?["ok"] as? Bool == true}
            _=try await v.learningJavaScript(d,"({ok:(document.querySelectorAll('input[name=long-data]')[0].click(),document.querySelectorAll('input[name=long-ids]')[1].click(),true)})")
            return d
        }
        func rows(_ d:Document,_ first:Int,_ last:Int) async throws {
            _=try await v.learningJavaScript(d,"(()=>{const inputs=document.querySelectorAll('.row-range input'),set=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;[\(first),\(last)].forEach((value,i)=>{set.call(inputs[i],String(value));inputs[i].dispatchEvent(new Event('input',{bubbles:true}));});return {ok:true};})()")
            try await ProviderLearningTests.wait {(try? await v.learningJavaScript(d,"({ok:document.querySelectorAll('.row-range input')[0].value==='\(first)'&&document.querySelectorAll('.row-range input')[1].value==='\(last)'})"))?["ok"] as? Bool == true}
        }
        func submit(_ d:Document) async throws {
            _=try await v.learningJavaScript(d,"({ok:(document.querySelector('form').requestSubmit(),true)})")
        }
        func retry(_ d:Document,_ last:Int) async throws {
            try await ProviderLearningTests.wait {(try? await v.learningJavaScript(d,"({ok:groupState.prompt?.kind==='grid'&&!!groupState.prompt.error&&!!document.querySelector('.error')})"))?["ok"] as? Bool == true}
            let state=try await v.learningJavaScript(d,"({first:document.querySelectorAll('.row-range input')[0]?.value,last:document.querySelectorAll('.row-range input')[1]?.value,data:document.querySelectorAll('input[name=long-data]')[0]?.checked??false,identifier:document.querySelectorAll('input[name=long-ids]')[1]?.checked??false})")
            guard state["first"] as? String=="2",state["last"] as? String==String(last),state["data"] as? Bool==true,state["identifier"] as? Bool==true else {
                throw ChatGPTTutor.Failure(message:"Rejected grouping selection was not preserved: \(state)")
            }
        }

        let anova=try await open("OneWay");defer {v.remove(anova)}
        try await rows(anova,2,5);try await submit(anova) // Only group A: the engine rejects it.
        try await retry(anova,5)
        try await rows(anova,2,8);try await submit(anova)
        try await ProviderLearningTests.wait {anova.completedJobID != nil}
        let result=try await v.learningJavaScript(anova,"window.groupState")
        let history=result["history"] as! [[String:Any]],input=history.first{$0["name"] as? String=="data"}!["value"] as! [String:Any]
        let columns=input["columns"] as! [[String:Any]],range=input["range"] as! [String:Any]
        precondition(columns[0]["values"] as? [Int]==[2,3,4,5] && columns[1]["values"] as? [Int]==[6,7,8] && range["firstRow"] as? Int==2 && range["lastRow"] as? Int==8)
        // The engine's record of the run comes with the completed output: a long layout is recorded as its pivoted groups, entered
        // (as the Windows pivots leave them), so the groups' values are what the R script will hold.
        func record(_ output:[String:Any]) throws -> [String:Any] {
            guard let text=output["record"] as? String, let object=try JSONSerialization.jsonObject(with:Data(text.utf8)) as? [String:Any] else { throw NSError(domain:"GroupIdentifierTests",code:1,userInfo:[NSLocalizedDescriptionKey:"the completed output carries no record of the run"]) }
            return object
        }
        let recorded=(try record(result)["inputs"] as? [[String:Any]])?.first{$0["name"] as? String=="data"}
        let groups=(recorded?["columns"] as? [[String:Any]] ?? []).map{($0["values"] as? [Any] ?? []).compactMap{($0 as? NSNumber)?.intValue}}
        precondition(recorded?["kind"] as? String=="entered" && groups.count>=2 && groups[0]==[2,3,4,5] && groups[1]==[6,7,8],"the record's groups: \(String(describing:recorded))")
        precondition(UserDefaults.standard.dictionary(forKey:"analysisDefaults")?["selectGroupsByIdentifier"] as? Bool==true)
        print("PASS: native group roles and custom rows survive rejection; corrected selection reaches ANOVA, input history and R; layout preference saved")

        let paired=try await open("TPaired");defer {v.remove(paired)}
        try await rows(paired,2,6);try await submit(paired) // Unequal groups: decline padding.
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(paired,"({ok:groupState.prompt?.kind==='boolean'&&groupState.prompt.prompt.includes('unequal length')&&!!document.querySelector('[role=alertdialog] button')})"))?["ok"] as? Bool == true}
        _=try await v.learningJavaScript(paired,"({ok:(Array.from(document.querySelectorAll('[role=alertdialog] button')).find(b=>b.textContent==='Cancel').click(),true)})")
        do {try await retry(paired,6)} catch {
            print("Paired retry diagnostic",try await v.learningJavaScript(paired,"({state:groupState,text:document.body.innerText})"));fflush(stdout)
            throw error
        }
        print("PASS: declining the unequal-group warning preserves the original data roles and custom row range")

        // Assign two separate parts of the same physical column, following the real worksheet/form bridge.
        let split = try await open("TUnpaired"); defer {v.remove(split)}
        func ui(_ doc:Document, _ test:String) async throws {
            try await ProviderLearningTests.wait {(try? await v.learningJavaScript(doc,"({ok:("+test+")})"))?["ok"] as? Bool == true}
        }
        func click(_ doc:Document, _ label:String) async throws {
            let selector="Array.from(document.querySelectorAll('button')).find(b=>b.textContent==="+v.jsString(label)+"&&!b.disabled)"
            try await ui(doc,"!!"+selector)
            _=try await v.learningJavaScript(doc,"({ok:("+selector+".click(),true)})")
        }
        _=try await BetaFeedbackTests.asyncJavaScript(grid,"await statsDirectGrid.loadWorkbook({name:'Split',sheets:[{name:'Input',columns:2,rows:20,headerRow:false,cells:[...['A','A','A','B','B','B'].map((text,i)=>({col:0,row:11+i,text,kind:'text'})),...[1,2,3,6,8,10].map((n,i)=>({col:0,row:1+i,text:String(n),kind:'number'}))]}]});return {ok:true};")
        try await ui(grid,"statsDirectGrid.analysisSource().sheetName==='Input'")
        try await click(split,"Refresh worksheet")
        try await ui(split,"document.querySelector('.source')?.textContent.includes('Split')")
        func pick(_ row:Int,_ count:Int,_ expected:String) async throws {
            try await ui(grid,"document.querySelector('.range-picker strong')?.textContent.toLowerCase().includes("+v.jsString(expected)+")")
            _=try await v.learningJavaScript(grid,"({ok:statsDirectGrid.selectCells({x:0,y:"+String(row)+",width:1,height:"+String(count)+"})})")
            try await ui(grid,"document.querySelector('.range-picker div span')?.textContent==='A"+String(row+1)+":A"+String(row+count)+"'")
            try await click(grid,"Use selection")
        }
        try await click(split,"Select ranges in worksheet…")
        try await ui(grid,"!!document.querySelector('.range-picker')")
        precondition(v.active === grid)
        try await click(grid,"Cancel")
        try await ProviderLearningTests.wait {v.active === split}
        try await click(split,"Select ranges in worksheet…")
        try await pick(11,6,"identifier")
        try await pick(1,5,"values")
        try await ui(split,"document.querySelectorAll('.worksheet-slice').length===2")
        try await submit(split)
        try await ui(split,"groupState.prompt?.error?.includes('6 data rows') && document.querySelectorAll('.worksheet-slice').length===2")
        try await ui(split,"!!document.querySelector('button[aria-label=\"Change Input!A2:A6\"]')")
        _=try await v.learningJavaScript(split,"({ok:(document.querySelector('button[aria-label=\"Change Input!A2:A6\"]').click(),true)})")
        try await pick(1,6,"values")
        try await ui(split,"Array.from(document.querySelectorAll('.worksheet-slice legend')).some(e=>e.textContent==='Input!A2:A7')")
        try await submit(split)
        try await ProviderLearningTests.wait {split.completedJobID != nil}
        let splitRecord=try record(try await v.learningJavaScript(split,"window.groupState"))
        let frame=(splitRecord["inputs"] as! [[String:Any]]).first{$0["name"] as? String=="data"}!
        let samples=(frame["columns"] as! [[String:Any]]).map{$0["values"] as! [Int]}
        precondition(samples==[[1,2,3],[6,8,10]])
        print("PASS: worksheet picker Cancel returns to the form; offset group IDs and values in one column survive a refused shorter input and produce both expected samples")
        v.tabs.selectTabViewItem(grid.item)
        _=try await v.learningJavaScript(grid,"({ok:statsDirectGrid.selectCells({x:0,y:11,width:1,height:6,stack:[{x:0,y:1,width:1,height:6}]})})")
        try await ui(grid,"statsDirectGrid.analysisSource().slices?.length===2")
        let preselected=try await open("TUnpaired",preselected:true); defer {v.remove(preselected)}
        try await submit(preselected)
        try await ui(preselected,"document.body.innerText.includes('Choose a role for each selected range.')")
        _=try await v.learningJavaScript(preselected,"(()=>{const fields=Array.from(document.querySelectorAll('.worksheet-slice')).map(f=>f.querySelector('select'));['data','id'].forEach((role,i)=>{fields[i].value=role;fields[i].dispatchEvent(new Event('change',{bubbles:true}));});return {ok:true};})()")
        try await ui(preselected,"Array.from(document.querySelectorAll('.worksheet-slice')).map(f=>f.querySelector('select').value).join(',')==='data,id'")
        try await submit(preselected)
        try await ProviderLearningTests.wait {preselected.completedJobID != nil}
        let pickedRecord=try record(try await v.learningJavaScript(preselected,"window.groupState"))
        let pickedFrame=(pickedRecord["inputs"] as! [[String:Any]]).first{$0["name"] as? String=="data"}!
        precondition((pickedFrame["columns"] as! [[String:Any]]).map{$0["values"] as! [Int]}==samples)
        print("PASS: preselected disjoint ranges require explicit roles and match guided worksheet picking")
        _=try await BetaFeedbackTests.asyncJavaScript(grid,"await statsDirectGrid.loadWorkbook({name:'Nested long data',sheets:[{name:'Nested',columns:3,rows:12,headerRow:false,cells:[[1,2,3,2,3,5,4,5,7,6,7,9],['01','01','01','01','01','01','1','1','1','1','1','1'],['east','east','east','west','west','west','north','north','north','south','south','south']].flatMap((values,col)=>values.map((text,row)=>({col,row,text:String(text),kind:col?'text':'number'})))}]});return {ok:true};")
        let nested=v.newDocument(kind:"operation",title:"Nested identifiers fixture",url:v.root.appendingPathComponent("Grid/operation.html"))
        defer {v.remove(nested)}
        nested.operationSourceID=grid.id
        try await ProviderLearningTests.wait {nested.operationReady && nested.operationSourceSnapshot != nil}
        _=try await v.learningJavaScript(nested,"(()=>{const update=statsDirectOperation.update;statsDirectOperation.update=s=>{window.groupState=s;update(s);};return {ok:true};})()")
        nested.operationName="TwoWayNested";v.startOperation(nested)
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(nested,"({ok:window.groupState?.prompt?.name==='layout2d'&&document.querySelectorAll('.choices input').length===2})"))?["ok"] as? Bool == true}
        _=try await v.learningJavaScript(nested,"({ok:(document.querySelectorAll('.choices input')[1].click(),true)})")
        try await submit(nested)
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(nested,"({ok:document.querySelectorAll('.roles fieldset').length===3})"))?["ok"] as? Bool == true}
        // Entered data can return to the layout choice without filling a throwaway table.
        _=try await v.learningJavaScript(nested,"({ok:(Array.from(document.querySelectorAll('button')).find(b=>b.textContent==='Enter / paste data').click(),true)})")
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(nested,"({ok:Array.from(document.querySelectorAll('button')).some(b=>b.textContent==='Use separate columns')})"))?["ok"] as? Bool == true}
        _=try await v.learningJavaScript(nested,"({ok:(Array.from(document.querySelectorAll('button')).find(b=>b.textContent==='Use separate columns').click(),true)})")
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(nested,"({ok:groupState.prompt?.name==='layout2d'&&document.querySelectorAll('.choices input').length===2})"))?["ok"] as? Bool == true}
        _=try await v.learningJavaScript(nested,"({ok:(document.querySelectorAll('.choices input')[1].click(),true)})")
        try await submit(nested)
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(nested,"({ok:document.querySelectorAll('.roles fieldset').length===3})"))?["ok"] as? Bool == true}
        _=try await v.learningJavaScript(nested,"({ok:(document.querySelectorAll('input[name=long-data]')[0].click(),document.querySelectorAll('input[name=long-ids]')[1].click(),document.querySelectorAll('input[name=long-block]')[2].click(),true)})")
        try await submit(nested)
        try await ProviderLearningTests.wait {nested.completedJobID != nil}
        let nestedResult=try await v.learningJavaScript(nested,"window.groupState")
        let nestedHistory=nestedResult["history"] as! [[String:Any]]
        let nestedColumns=(nestedHistory.first{$0["name"] as? String=="data2d"}!["value"] as! [String:Any])["columns"] as! [[String:Any]]
        precondition(nestedColumns.count==3 && nestedColumns[1]["mode"] as? String=="GroupIdentifiers")
        // The record holds the nested frame as the engine built it (a frame2d of subgroups), its titles keeping the numeric-looking
        // identifier "01" as the text label it is (not 1) and naming the blocks, so the R script sees the labels. A column without a
        // title is named by its letter, as on Windows.
        let nestedRecord=nestedResult["record"] as? String ?? ""
        precondition(nestedRecord.contains("\"kind\":\"frame2d\"") && nestedRecord.contains("B_01 (C_east)") && nestedRecord.contains("B_1 (C_north)"),"the nested record: \(nestedRecord)")
        print("PASS: native nested group/subgroup selection and layout fallback; distinct subgroups calculate; numeric-looking group identifiers stay as text in R")

        // Analysis of covariance from long data: a predictor column, two Y replicate columns and a group identifier column.
        _=try await BetaFeedbackTests.asyncJavaScript(grid,"await statsDirectGrid.loadWorkbook({name:'Covariance long data',sheets:[{name:'Covariance',columns:4,rows:6,headerRow:false,cells:[[1,2,3,2,3,4],[2,3,5,3,6,8],[3,4,6,4,7,9],['a','a','a','b','b','b']].flatMap((values,col)=>values.map((text,row)=>({col,row,text:String(text),kind:col<3?'number':'text'})))}]});return {ok:true};")
        let covariance=v.newDocument(kind:"operation",title:"Covariance identifiers fixture",url:v.root.appendingPathComponent("Grid/operation.html"))
        defer {v.remove(covariance)}
        covariance.operationSourceID=grid.id
        try await ProviderLearningTests.wait {covariance.operationReady && covariance.operationSourceSnapshot != nil}
        _=try await v.learningJavaScript(covariance,"(()=>{const update=statsDirectOperation.update;statsDirectOperation.update=s=>{window.groupState=s;update(s);};return {ok:true};})()")
        covariance.operationName="GroupedCovariance";v.startOperation(covariance)
        do {
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(covariance,"({ok:window.groupState?.prompt?.name==='layoutCovariance'&&document.querySelectorAll('.choices input').length===2})"))?["ok"] as? Bool == true}
        _=try await v.learningJavaScript(covariance,"({ok:(document.querySelectorAll('.choices input')[1].click(),true)})")
        try await submit(covariance)
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(covariance,"({ok:groupState.prompt?.name==='gcd'&&document.querySelectorAll('.roles fieldset').length===3&&document.querySelectorAll('input[name=long-outcomes]').length===4})"))?["ok"] as? Bool == true}
        _=try await v.learningJavaScript(covariance,"({ok:(document.querySelectorAll('input[name=long-data]')[0].click(),document.querySelectorAll('input[name=long-ids]')[3].click(),document.querySelectorAll('input[name=long-outcomes]')[1].click(),document.querySelectorAll('input[name=long-outcomes]')[2].click(),true)})")
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(covariance,"({ok:(document.querySelector('.selection')?.textContent??'').includes('Y:')&&document.querySelectorAll('input[name=long-outcomes]:checked').length===2})"))?["ok"] as? Bool == true}
        var covToken=(try await v.learningJavaScript(covariance,"({token:String(groupState.token)})"))["token"] as? String ?? ""
        try await submit(covariance)
        // Confidence uses the saved 95% default; only the predictor baseline asks.
        for _ in 0..<1 {
            let previous=covToken
            try await ProviderLearningTests.wait {(try? await v.learningJavaScript(covariance,"({ok:groupState.state==='input'&&String(groupState.token)!=='\(previous)'&&!groupState.prompt?.error})"))?["ok"] as? Bool == true}
            covToken=(try await v.learningJavaScript(covariance,"({token:String(groupState.token)})"))["token"] as? String ?? ""
            try await submit(covariance)
        }
        try await ProviderLearningTests.wait {covariance.completedJobID != nil}
        } catch {
            print("Covariance diagnostic",try await v.learningJavaScript(covariance,"({state:groupState,text:document.body.innerText})"));fflush(stdout)
            throw error
        }
        let covResult=try await v.learningJavaScript(covariance,"window.groupState")
        let covHistory=covResult["history"] as? [[String:Any]] ?? []
        try check((covHistory.first{$0["title"] as? String=="Confidence level"}?["value"] as? [String:Any])?["ci"] as? Int==95 && (covResult["html"] as? String ?? "").contains("95%"), "covariance must use the 95% default without another dialog")
        let covRecord=covHistory.first{$0["name"] as? String=="gcd"}?["value"] as? [String:Any] ?? [:]
        let covColumns=covRecord["columns"] as? [[String:Any]] ?? []
        try check(covColumns.count==4 && covColumns[3]["mode"] as? String=="GroupIdentifiers" && (covRecord["roles"] as? [String:Any])?["outcomes"] as? Int==2, "covariance record: \(covRecord)")
        try check(covHistory.first{$0["name"] as? String=="layoutCovariance"}?["value"] as? String=="identifiers", "layout record missing")
        // The engine's record of the covariance run (shared with Windows): the grouped data arrive as the engine's covariance input,
        // recorded by its kind and type name rather than its columns, and the engine's results follow; the identifiers' labels and
        // the confidence level stay in the history above (a parity point for the shared record, raised with Windows).
        let covRun=try record(covResult)
        let covInput=(covRun["inputs"] as? [[String:Any]])?.first
        try check(covInput?["name"] as? String=="gcd" && covInput?["kind"] as? String=="covariance", "covariance record input: \(String(describing:covInput))")
        try check(((covRun["values"] as? [String:Any])?["slope"] as? NSNumber)?.doubleValue==2, "covariance record must carry the engine's results: \(String(describing:covRun["values"]))")
        print("PASS: native analysis of covariance from long data: the layout choice, the X, Y replicate and identifier roles reach the engine, the input history and R")

    }
}
