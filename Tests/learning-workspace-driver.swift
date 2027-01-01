import Cocoa
@main struct LearningWorkspaceTests {
    @MainActor static func main() {
        let app=NSApplication.shared;app.setActivationPolicy(.regular)
        let viewer=Viewer();app.delegate=viewer
        let fixtureRoot=URL(fileURLWithPath:FileManager.default.currentDirectoryPath)
        viewer.chatGPTTutor=ChatGPTTutor(executable:fixtureRoot.appendingPathComponent("Tests/mock-chatgpt-server.py"),storage:fixtureRoot.appendingPathComponent(".build/startup-chatgpt-mock"),resources:viewer.root.appendingPathComponent("Tutor"))
        DispatchQueue.main.asyncAfter(deadline:.now()+0.5) {
            Task { @MainActor in
                do { try await run(viewer); print("PASS: native WKWebView context integration") }
                catch { print("FAIL:",error.localizedDescription); fflush(stdout); exit(1) }
                fflush(stdout)
                if !CommandLine.arguments.contains("--stay-open") { viewer.closeApproved=true;app.terminate(nil) }
            }
        }
        app.run()
    }
    @MainActor static func wait(_ condition: () async throws -> Bool) async throws {
        for _ in 0..<100 {
            if try await condition() { return }
            try await Task.sleep(nanoseconds:100_000_000)
        }
        throw ChatGPTTutor.Failure(message:"Timed out waiting for the learning workspace")
    }
    @MainActor static func run(_ v:Viewer) async throws {
        let fixtureFolder=URL(fileURLWithPath:FileManager.default.currentDirectoryPath).appendingPathComponent("Tests/Fixtures/Excel")
        v.openExampleWorkbook()
        var grid:Document?
        for _ in 0..<100 {
            if let doc=v.documents.last(where:{$0.kind=="grid" && $0.workbookName=="test.xlsx"}), doc.pendingWorkbook == nil,
               (try? await v.learningJavaScript(doc,"window.statsDirectGrid.tutorInfo()")) != nil {grid=doc;break}
            try await Task.sleep(nanoseconds:100_000_000)
        }
        guard let grid else { throw ChatGPTTutor.Failure(message:"Example workbook failed to load") }
        let info=try await v.learningJavaScript(grid,"window.statsDirectGrid.tutorInfo()")
        let sheets=info["sheets"] as! [[String:Any]]
        var target:([String:Any],[Int])?
        for sheet in sheets {
            let cols=(sheet["columns"] as! [[String:Any]]).filter{String(describing:$0["title"] ?? "").lowercased().contains("pefr")}
            if cols.count==2 {target=(sheet,cols.map{$0["index"] as! Int});break}
        }
        guard let (sheet,columns)=target else {throw ChatGPTTutor.Failure(message:"PEFR columns were not found: \(info)")}
        v.openLearning()
        let learn=v.documents.first{$0.kind=="learn"}!
        for _ in 0..<100 {
            if (try? await v.learningJavaScript(learn,"({ready:!!document.getElementById('question')})"))?["ready"] as? Bool == true {break}
            try await Task.sleep(nanoseconds:100_000_000)
        }
        precondition(learn.learningSourceID == "__none__")
        let typed=try await v.learningJavaScript(learn,"(()=>{const question=document.getElementById('question'),name=document.body.appendChild(document.createElement('input'));for(const field of [question,name])field.dispatchEvent(new FocusEvent('focusin',{bubbles:true}));const kept={question:question.spellcheck&&question.getAttribute('autocorrect')==='off',name:!name.spellcheck};name.remove();return kept;})()")
        precondition(typed["question"] as? Bool == true && typed["name"] as? Bool == true, "typed words are changed in Learning: \(typed)")
        learn.learningRequestID="native-fixture"
        let defaultScope=LearningWorkspace(v,learn,"native-fixture")
        try await defaultScope.authorize { _ in fatalError("Default sharing asked for consent") }
        let defaultOverview=try await defaultScope.overview()
        precondition((defaultOverview["documents"] as! [Any]).isEmpty)
        learn.learningSourceID=grid.id;learn.learningRequestID="native-fixture"
        let workspace=LearningWorkspace(v,learn,"native-fixture")
        precondition(workspace.allowed.isEmpty)
        let before=try await workspace.overview()
        precondition((before["documents"] as! [Any]).isEmpty && before["focusedDocumentId"] as? String == "")
        do {_=try await workspace.call("statsdirect_read_data",["documentId":grid.id]);fatalError("Read before consent")}catch{precondition(error.localizedDescription.contains("no longer available"))}
        let cancelled=LearningWorkspace(v,learn,"native-fixture")
        do {try await cancelled.authorize {_ in .cancel};fatalError("Cancellation ignored")}catch{precondition(error.localizedDescription.contains("cancelled"))}
        precondition(cancelled.allowed.isEmpty)
        // Exercise the real native confirmation: Share is disabled until the checkbox is selected.
        let authorization=Task {try await workspace.authorize()}
        try await wait {v.window.attachedSheet != nil}
        func buttons(_ view:NSView)->[NSButton] { (view as? NSButton).map{[$0]} ?? view.subviews.flatMap(buttons) }
        let sheetWindow=v.window.attachedSheet!,controls=buttons(sheetWindow.contentView!)
        let share=controls.first{$0.title=="Share for This Session"}!,confirm=controls.first{$0.title.hasPrefix("I have checked")}!
        precondition(!share.isEnabled && confirm.state == .off)
        // Synthetic fixture only: no live AI connection is used by this test.
        confirm.performClick(nil);precondition(share.isEnabled);share.performClick(nil)
        try await authorization.value
        precondition(workspace.allowed == [grid.id])
        let saved=try JSONSerialization.jsonObject(with:Data(contentsOf:v.learningFolder.appendingPathComponent("portfolio.json"))) as! [String:Any]
        let confirmations=saved["sharingConsents"] as! [[String:Any]]
        precondition(confirmations.count==1 && confirmations[0]["noPersonIdentifiers"] as? Bool==true)
        precondition((confirmations[0]["documents"] as! [[String:Any]]).map{$0["id"] as! String} == [grid.id])
        try await learn.web.evaluateJavaScript(String(contentsOfFile:".build/feedback-renderer.js",encoding:.utf8))
        let savedJSON=String(decoding:try JSONSerialization.data(withJSONObject:saved),as:UTF8.self)
        let recordHTML=try await learn.web.evaluateJavaScript("window.feedbackRecord(\(savedJSON))") as! String
        precondition(recordHTML.contains("Document sharing confirmations") && recordHTML.contains("document-sharing-v2") && recordHTML.contains("no person identifiers"))
        print("PASS: lessons-only default; no metadata or cells before native consent; unchecked confirmation blocks Share; consent persisted before access")
        let overview=try await workspace.call("statsdirect_workspace",[:]);precondition(!(overview["documents"] as! [Any]).isEmpty)
        let data=try await workspace.call("statsdirect_read_data",["documentId":grid.id,"sheetIndex":sheet["index"]!,"columns":columns])
        precondition(data["rowCount"] as? Int==9)
        let first=(data["columns"] as! [[String:Any]])[0]["values"] as! [String]
        precondition(first==[312,242,340,388,296,254,391,402,290].map(String.init))
        let result=try await workspace.call("statsdirect_run_analysis",["operation":"TPaired","datasetId":data["datasetId"]!,"agreement":true])
        precondition(result["state"] as? String=="complete" && result["hasSVG"] as? Bool==true)
        let again=try await workspace.call("statsdirect_run_analysis",["operation":"TPaired","datasetId":data["datasetId"]!,"agreement":true])
        precondition(again["resultId"] as? String==result["resultId"] as? String)
        let report=v.documents.first{$0.id==result["reportId"] as? String}!
        precondition(report.reportEntries?.count==1 && report.lastRecordEntry != nil && report.reportEntries![0].recipe && v.active===learn)
        precondition(!report.reportEntries![0].body.contains("<details>"),"tutor report keeps the run record without displaying its code")
        print("PASS: real test.xlsx → exact nine PEFR pairs → engine → one active report with SVG and R link; repeated request reuses result")
        try await wait {
            guard !report.web.isLoading else { return false }
            return (try? await report.web.evaluateJavaScript("!!document.querySelector('.report-body h1')")) as? Bool == true
        }
        let presentation = try await report.web.evaluateJavaScript("({titles:[...document.querySelectorAll('.report-body h1')].map(h=>h.textContent.trim()),ci:getComputedStyle(document.querySelector('.report-body .ci')).color,pval:getComputedStyle(document.querySelector('.report-body .pval')).color})") as! [String:Any]
        let titles = presentation["titles"] as! [String]
        guard titles.filter({ $0 == "Paired t test" }).count == 1, Set(titles).count == titles.count,
              presentation["ci"] as? String == "rgb(0, 0, 255)", presentation["pval"] as? String == "rgb(0, 127, 0)" else {
            throw ChatGPTTutor.Failure(message: "Tutor results must retain each engine heading once and the same Creole styles as menu-run analyses: \(presentation)")
        }
        print("PASS: tutor-generated results retain each engine heading once and the common report styles")
        grid.gridVersion += 1
        do {_=try await workspace.call("statsdirect_run_analysis",["operation":"TPaired","datasetId":data["datasetId"]!]);throw ChatGPTTutor.Failure(message:"Stale worksheet accepted")} catch {precondition(error.localizedDescription.contains("changed"))}
        let r=v.newDocument(kind:"r",title:"R context fixture");let pane=RPane(script:"mean(c(1, 2, 3))");r.rPane=pane;r.item.view=pane.view;pane.console.string="[1] 2\n"
        // Documents opened after Send are excluded from that earlier question.
        do {_=try await workspace.call("statsdirect_read_document",["documentId":r.id]);throw ChatGPTTutor.Failure(message:"New document leaked into old scope")}catch{precondition(error.localizedDescription.contains("no longer available"))}
        learn.learningSourceID=""
        let current=LearningWorkspace(v,learn,"native-fixture")
        try await current.authorize {_ in .share}
        let rRead=try await current.call("statsdirect_read_document",["documentId":r.id]);precondition(rRead["output"] as? String=="[1] 2\n")
        for _ in 0..<40 where report.web.isLoading {try await Task.sleep(nanoseconds:100_000_000)}
        let reportRead=try await current.call("statsdirect_read_document",["documentId":report.id]);precondition((reportRead["text"] as? String ?? "").contains("56.111111"))
        let help=try await current.call("statsdirect_method_help",["operation":"TPaired"]);precondition((help["text"] as? String ?? "").lowercased().contains("paired"))
        // As on Windows 5.4.4: Learning's own read says when its titles are only column positions, and not otherwise.
        precondition(data["columnTitles"] == nil,"a read whose columns all have headings has no sentence about titles")
        let box="(()=>{document.querySelector('.worksheet-options input[type=checkbox]').click();return {ok:true}})()"
        _=try await v.learningJavaScript(grid,box)
        let unticked=LearningWorkspace(v,learn,"native-fixture")
        try await unticked.authorize {_ in .share}
        let untitled=try await unticked.call("statsdirect_read_data",["documentId":grid.id,"sheetIndex":sheet["index"]!,"columns":columns])
        _=try await v.learningJavaScript(grid,box)
        precondition(untitled["headerRow"] as? Bool==false && untitled["columnTitles"] as? String==ScriptAIContext.positionTitles,
                     "Learning's read without headings says that its titles are column positions")
        print("PASS: Learning's worksheet read says when its titles are only column positions, as the AI panes do")
        let declined=LearningWorkspace(v,learn,"native-fixture")
        try await declined.authorize {_ in .lessonsOnly}
        precondition(declined.allowed.isEmpty && learn.learningSourceID == "__none__")
        let isolated=LearningWorkspace(v,learn,"native-fixture");precondition(isolated.allowed.isEmpty)
        do {_=try await isolated.call("statsdirect_read_data",["documentId":grid.id]);throw ChatGPTTutor.Failure(message:"Lessons-only allowed worksheet reading")}catch{precondition(error.localizedDescription.contains("no longer available"))}
        learn.learningRequestID=nil
        do {_=try await current.call("statsdirect_workspace",[:]);throw ChatGPTTutor.Failure(message:"Cancelled question retained access")}catch is CancellationError{}
        print("PASS: stale data, closed scope, lesson-only sharing and cancelled questions rejected; help/report/R context readable")
        // The checks from here on follow those above, which hold a workspace authorized earlier: a new document's consent moves the
        // sharing revision, which that workspace then reads as a changed selection.
        learn.learningRequestID="native-fixture"
        // These checks load workbooks of their own in a worksheet of their own: other suites use the example after this one in the same process.
        let own=v.newDocument(kind:"grid",title:"OWN_WORKBOOK",url:v.root.appendingPathComponent("Grid/index.html"))
        try await wait {(try? await own.web.evaluateJavaScript("!!window.statsDirectGrid")) as? Bool==true}
        learn.learningSourceID=own.id
        func asked(_ name:String,_ sheet:String) async throws -> LearningWorkspace {
            _=try await v.learningJavaScript(own,"(statsDirectGrid.loadWorkbook({name:'\(name)',sheets:[{name:'Data',headerRow:true,\(sheet)}]}),{ok:true})")
            try await wait {(try? await v.learningJavaScript(own,"window.statsDirectGrid.tutorInfo()"))?["workbook"] as? String==name}
            try await Task.sleep(nanoseconds:500_000_000)
            // Another workbook, and rows that are hidden or shown, withdraw an earlier agreement, so each is asked about in a question of its own.
            let question=LearningWorkspace(v,learn,"native-fixture");try await question.authorize {_ in .share}
            return question
        }
        // A column of dates is read as its dates and calculated as their day numbers, as an analysis form does.
        let visits=["2020-06-05","2020-06-08","2020-06-12","2020-06-21","2020-06-28"]
        let cells=visits.enumerated().map{"{col:0,row:\($0.offset+1),text:'\($0.element) 00:00:00',kind:'datetime'}"}.joined(separator:",")
        let visited=try await asked("Visits.xlsx","columns:1,rows:6,cells:[{col:0,row:0,text:'Visit',kind:'text'},\(cells)]")
        let dates=try await visited.call("statsdirect_read_data",["documentId":own.id,"sheetIndex":0,"columns":[0]])
        precondition((dates["columns"] as! [[String:Any]])[0]["values"] as! [String]==visits)
        let described=try await visited.call("statsdirect_run_analysis",["operation":"UnivariateSummary","datasetId":dates["datasetId"]!])
        precondition(described["state"] as? String=="complete" && (described["text"] as? String)?.contains("43996.8")==true,"dates are described by their day numbers: \(described)")
        print("PASS: a column of dates is read as dates and calculated as day numbers")
        // Hidden rows are left out of the assistant's analysis as they are of the user's own (Windows 5.4.22).
        let was=[10,12,9,777,14,11,13,8,15,12,888],became=[12,13,12,1,15,14,15,9,18,15,2]
        let pairs=was.indices.map{"{col:0,row:\($0+1),text:'\(was[$0])',kind:'number'},{col:1,row:\($0+1),text:'\(became[$0])',kind:'number'}"}.joined(separator:",")
        func paired(_ hidden:String,_ name:String) async throws -> (question:LearningWorkspace,read:[String:Any],run:[String:Any]) {
            let question=try await asked(name,"columns:2,rows:14,hiddenSpans:\(hidden),cells:[{col:0,row:0,text:'Before',kind:'text'},{col:1,row:0,text:'After',kind:'text'},\(pairs)]")
            let read=try await question.call("statsdirect_read_data",["documentId":own.id,"sheetIndex":0,"columns":[0,1],"firstRow":2,"lastRow":12])
            return (question,read,try await question.call("statsdirect_run_analysis",["operation":"TPaired","datasetId":read["datasetId"]!]))
        }
        let shownOnly=try await paired("[{first:4,last:4},{first:11,last:11}]","Hidden.xlsx"),every=try await paired("[]","Shown.xlsx")
        func says(_ run:[String:Any],_ words:String)->Bool {(run["text"] as? String ?? "").contains(words)}
        precondition(shownOnly.read["rowCount"] as? Int==9 && shownOnly.read["worksheetRows"] as? String=="2-4, 6-11" && shownOnly.read["hiddenRowNames"]==nil,"\(shownOnly.read)")
        precondition(shownOnly.run["state"] as? String=="complete" && says(shownOnly.run,"2.111111") && !says(every.run,"2.111111"),"the nine pairs that show have a mean difference of 2.111111: \(shownOnly.run["text"] ?? "")")
        let ranRecord=v.documents.first{$0.id==shownOnly.run["reportId"] as? String}?.reportEntries?.first{$0.id==shownOnly.run["resultId"] as? String}?.record ?? ""
        precondition(ranRecord.contains("\"contiguousSource\":false"),"the record says that rows between the first and the last were left out")
        _=try await v.learningJavaScript(own,"(statsDirectGrid.selectRows([[6,7]]),statsDirectGrid.worksheetCommand('hideRows'))")
        try await Task.sleep(nanoseconds:300_000_000)
        do {_=try await every.question.call("statsdirect_run_analysis",["operation":"TUnpaired","datasetId":every.read["datasetId"]!]);throw ChatGPTTutor.Failure(message:"Rows hidden since the read were accepted")} catch {precondition(error.localizedDescription.contains("changed"),error.localizedDescription)}
        print("PASS: the assistant's analysis leaves out hidden rows as the user's own does, and rows hidden since the read refuse it")
        v.remove(own)
        // Reliability audit A3. Without a workbook session, refuse A4 = B4*2 even if the file saved 30.
        // The literal rows above it are usable. Entering the same formula on a fresh sheet starts the native
        // session and verifies the full read.
        let staleBook=v.newDocument(kind:"grid",title:"STALE_WORKBOOK",url:v.root.appendingPathComponent("Grid/index.html"))
        try await wait {(try? await staleBook.web.evaluateJavaScript("!!window.statsDirectGrid")) as? Bool==true}
        func shows(_ line: String) async -> Bool {((try? await staleBook.web.evaluateJavaScript("statsDirectGrid.csvData()")) as? String)?.contains(line)==true}
        func staleWorkspace(_ a4: String?, edit: Bool = false) async throws -> LearningWorkspace {
            let fourth = a4 ?? "{col:0,row:3,text:'',kind:'blank'}"
            _=try await staleBook.web.evaluateJavaScript("statsDirectGrid.applyWorkbook({name:'STALE_WORKBOOK',formulaCount:\(a4 == nil ? 0 : 1),sheets:[{name:'S',rows:6,columns:2,headerRow:true,cells:[{col:0,row:0,text:'Response',kind:'text'},{col:0,row:1,text:'10',kind:'number'},{col:0,row:2,text:'20',kind:'number'},\(fourth),{col:1,row:3,text:'15',kind:'number'}]}]});true")
            if a4 == nil {
                // Use the page's formula-entry path rather than injecting the result or a mock session.
                _ = try await staleBook.web.callAsyncJavaScript("""
                const session = window.statsDirectFormulaSession, w = session.workbook;
                if (!w.sheets[0].store.type([[0, 3, '=B4*2']])) throw Error('A4 was not entered');
                w.changed();
                await session.queue;
                if (session.info?.engine !== 'csharp' || statsDirectGrid.calculationStatus().status !== 'ready')
                    throw Error('A4 was not verified by the formula engine');
                return true;
                """, arguments: [:], in: nil, contentWorld: .page)
                try await wait { await shows("30,15") }
            } else {
                // With no session csvData suppresses a saved value. Wait for the new page before editing it.
                try await wait { await shows(",15") }
                if edit {
                    _ = try await staleBook.web.evaluateJavaScript("statsDirectGrid.setCellText({col:1,row:3,text:'50'});true")
                    try await wait { await shows(",50") }
                }
            }
            var settled=staleBook.gridVersion
            for _ in 0..<20 { try await Task.sleep(nanoseconds:100_000_000); if staleBook.gridVersion==settled { break }; settled=staleBook.gridVersion }
            learn.learningSourceID=staleBook.id
            let workspace=LearningWorkspace(v,learn,"native-fixture")
            try await workspace.authorize {_ in .share}
            return workspace
        }
        func staleValues(_ read: [String:Any]) -> [String] { ((read["columns"] as? [[String:Any]])?.first?["values"] as? [Any] ?? []).compactMap { $0 as? String } }
        let missingA4="{col:0,row:3,text:'',kind:'blank',formula:'B4*2'}", cachedA4="{col:0,row:3,text:'30',kind:'number',formula:'B4*2'}"
        let staleCases:[(String,Bool,[String:Any],String)]=[(missingA4,false,["lastRow":4],"A2:A4 with A4's result never saved"),(missingA4,false,[:],"rows from 2 with no last row and A4's result never saved"),
                                                            (cachedA4,false,["lastRow":4],"A2:A4 with an unverified saved 30"),(cachedA4,false,[:],"the unverified saved 30 without a last row"),
                                                            (cachedA4,true,["lastRow":4],"A2:A4 after an edit made A4's saved result stale"),(cachedA4,true,[:],"rows from 2 with no last row after the edit")]
        for (a4,edited,extra,what) in staleCases {
            let workspace=try await staleWorkspace(a4,edit:edited)
            let args=extra.merging(["documentId":staleBook.id,"columns":[0],"firstRow":2]){a,_ in a}
            do {_=try await workspace.call("statsdirect_read_data",args);throw NSError(domain:"Learning",code:1,userInfo:[NSLocalizedDescriptionKey:"A3: Learning read allowed: "+what])}
            catch let error as ChatGPTTutor.Failure {
                precondition(error.message == "Formula results are on hold. The formulas of this workbook are not calculated here. The worksheet was not read." && workspace.rData.isEmpty && workspace.datasets.isEmpty,"A3: Learning refuses "+what+" before any dataset or R data (\(error.message))")
            }
        }
        let shortWorkspace=try await staleWorkspace(missingA4)
        let shortRead=try await shortWorkspace.call("statsdirect_read_data",["documentId":staleBook.id,"columns":[0],"firstRow":2,"lastRow":3])
        precondition(staleValues(shortRead)==["10","20"] && shortWorkspace.rData.contains("c(10, 20)"),"A3 control: Learning reads a deliberately shorter range above the missing result")
        let validWorkspace=try await staleWorkspace(nil)
        let validRead=try await validWorkspace.call("statsdirect_read_data",["documentId":staleBook.id,"columns":[0],"firstRow":2])
        precondition(staleValues(validRead)==["10","20","30"] && validWorkspace.rData.contains("c(10, 20, 30)") && validRead["unavailableCell"]==nil,"A3 control: Learning reads the verified result")
        v.remove(staleBook);learn.learningSourceID=grid.id;v.tabs.selectTabViewItem(learn.item)
        learn.learningRequestID=nil
        print("PASS: reliability audit A3: Learning refuses a read with an unverified formula result, with or without a last row, before any dataset or R data; shorter ranges and verified results are read")
        // An array formula on hold (Mac 1.4.0; Tests/make-held-workbook.py). When the user takes StatsDirect's results for it, that is no edit, but
        // the worksheet then has six pairs in place of three: what was read before is not calculated any more.
        v.openExcelURL(fixtureFolder.appendingPathComponent("held-array.xlsx"))
        try await wait {
            guard let doc=v.documents.last(where:{$0.kind=="grid" && $0.workbookName=="held-array.xlsx"}),doc.pendingWorkbook==nil else {return false}
            return (try? await doc.web.evaluateJavaScript("!!document.querySelector('.review-calculation')")) as? Bool==true
        }
        let held=v.documents.last{$0.kind=="grid" && $0.workbookName=="held-array.xlsx"}!
        learn.learningSourceID=held.id;learn.learningRequestID="native-fixture"
        let reviewed=LearningWorkspace(v,learn,"native-fixture");try await reviewed.authorize {_ in .share}
        func heldPairs(_ rows:[String:Any]) async throws -> [String:Any] {try await reviewed.call("statsdirect_read_data",rows.merging(["documentId":held.id,"columns":[1,2]]){a,_ in a})}
        func refusal(_ work:() async throws -> Void) async -> String {do {try await work();return "nothing was refused"} catch {return error.localizedDescription}}
        let six:[String:Any]=["firstRow":2,"lastRow":7],doubt=await refusal {_=try await heldPairs(six)}
        precondition(doubt.hasPrefix("Cell B5 is empty, but the array formula in A5 may fill it. Cell A5 is on hold"),doubt)
        let whole=await refusal {_=try await heldPairs([:])}
        precondition(whole.hasPrefix("Cell B5 is empty, but the array formula in A5 may fill it. Cell A5 is on hold"),whole)
        let known=try await heldPairs(["firstRow":2,"lastRow":4])
        precondition(staleValues(known)==["20","40","60"],"the explicit three pairs above the possible spill are available")
        _=try await reviewed.call("statsdirect_run_analysis",["operation":"TPaired","datasetId":known["datasetId"]!])
        let (edits,dirty,content)=(held.gridVersion,held.gridDirty,held.contentVersion)
        _=try await held.web.evaluateJavaScript("document.querySelector('.use-calculation').click();true")
        try await wait {
            guard held.contentVersion==content+1 else {return false}
            return (try? await held.web.evaluateJavaScript("!document.querySelector('.review-calculation') && String(statsDirectGrid.columnValues({columns:[1],first:7,last:7}).columns[0].values[0])==='8'")) as? Bool==true
        }
        precondition(held.gridVersion==edits && held.gridDirty==dirty && !dirty,"taking results is no edit, and there is nothing to save")
        for operation in ["TPaired","TUnpaired"] {
            let refused=await refusal {_=try await reviewed.call("statsdirect_run_analysis",["operation":operation,"datasetId":known["datasetId"]!])}
            precondition(refused=="The worksheet has changed. Read the data again before calculating.",operation+": "+refused)
        }
        let now=try await heldPairs(six),fresh=try await reviewed.call("statsdirect_run_analysis",["operation":"TPaired","datasetId":now["datasetId"]!])
        precondition(staleValues(now)==["20","40","60","2","5","8"] && says(fresh,"10.333333"),"six pairs with a mean difference of 10.333333: \(fresh["text"] ?? "")")
        v.remove(held);learn.learningSourceID=grid.id;v.tabs.selectTabViewItem(learn.item)
        print("PASS: selected cells beside an array on hold are refused, and data read before its results were taken are read again")
        // Each question still records its selected context, and an unsaved consent never grants access.
        learn.learningSourceID=grid.id;learn.learningRequestID="save-failure"
        let unsaved=LearningWorkspace(v,learn,"save-failure")
        _=try await v.learningJavaScript(learn,"(()=>{window.savedConsent=statsDirectLearn.recordSharingConsent;statsDirectLearn.recordSharingConsent=()=>{throw Error('Synthetic save failure');};return {ok:true};})()")
        do {try await unsaved.authorize {_ in .share};fatalError("Failed consent record accepted")}catch{}
        precondition(unsaved.allowed.isEmpty)
        _=try await v.learningJavaScript(learn,"({ok:(statsDirectLearn.recordSharingConsent=window.savedConsent,true)})")
        let changed=LearningWorkspace(v,learn,"save-failure")
        do {try await changed.authorize {_ in grid.gridVersion += 1;return .share};fatalError("Changed data accepted")}catch{precondition(error.localizedDescription.contains("changed"))}
        learn.learningRequestID=nil
        let oldPolicy=UserDefaults.standard.object(forKey:"DisableOnlineTutor")
        UserDefaults.standard.set(true,forKey:"DisableOnlineTutor")
        v.learningSettings(learn)
        do {try await v.chatGPTTutor.refreshAccount();fatalError("Disabled tutor refreshed account")}catch{precondition(error.localizedDescription.contains("disabled"))}
        do {_=try await v.chatGPTTutor.signIn();fatalError("Disabled tutor started sign-in")}catch{precondition(error.localizedDescription.contains("disabled"))}
        do {_=try await v.chatGPTTutor.converse(context:"",messages:[["role":"user","text":"Synthetic policy test"]]);fatalError("Disabled tutor sent question")}catch{precondition(error.localizedDescription.contains("disabled"))}
        do {_=try await changed.overview();fatalError("Disabled policy exposed workspace")}catch{precondition(error.localizedDescription.contains("disabled"))}
        // Host contract 2: Send and the tutor context are off. The header button says so and stays available, because it opens
        // AI Options, which shows the restriction (as on Windows).
        try await wait {(try? await v.learningJavaScript(learn,"({ok:document.getElementById('send').disabled && document.getElementById('workspaceChoice').disabled && !document.getElementById('settings').disabled && document.getElementById('settings').textContent==='AI restricted by policy'})"))?["ok"] as? Bool == true}
        _=try await v.learningJavaScript(learn,"({ok:(document.getElementById('settings').click(),true)})")
        try await wait {v.aiOptions.window.isVisible && v.aiOptions.status.stringValue == "Not connected" && v.aiOptions.primary.isHidden}
        v.aiOptions.window.performClose(nil)
        _=try await v.learningJavaScript(learn,"({ok:(document.getElementById('practiceNav').click(),true)})")
        let local=try await v.learningJavaScript(learn,"({practice:!document.getElementById('supported').disabled,lessons:!document.querySelector('[data-lesson]').disabled})")
        precondition(local["practice"] as? Bool==true && local["lessons"] as? Bool==true)
        _=try await v.learningJavaScript(learn,"({ok:(document.querySelector('[data-lesson]').click(),true)})")
        let offline=try await v.learningJavaScript(learn,"({example:!document.querySelector('[data-action=example]').disabled,r:!document.querySelector('[data-action=r]').disabled,help:!document.querySelector('[data-action=help]').disabled})")
        precondition(offline.values.allSatisfy{$0 as? Bool == true})
        UserDefaults.standard.set(oldPolicy,forKey:"DisableOnlineTutor")
        print("PASS: cancelled or unrecorded consent grants no access; edited data needs a fresh question; institution policy blocks account, sign-in, questions and tools while offline learning remains usable")
        // Context/account updates must preserve a draft being typed.
        _=try await v.learningJavaScript(learn,"({value:(document.getElementById('question').value='Draft survives a context refresh')})")
        v.learningSettings(learn)
        v.remove(r);learn.learningSourceID=grid.id;v.learningLastDocumentID=grid.id;v.tabs.selectTabViewItem(learn.item);v.refreshLearningWorkspace(learn)
        try await Task.sleep(nanoseconds:200_000_000)
        let draft=try await v.learningJavaScript(learn,"({value:document.getElementById('question').value})")
        precondition(draft["value"] as? String == "Draft survives a context refresh")
        learn.learningSourceID="__none__";v.refreshLearningWorkspace(learn)
    }
}
