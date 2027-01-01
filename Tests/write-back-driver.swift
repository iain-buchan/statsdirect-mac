import Cocoa

// A failed check ends the driver through its normal failure path (a printed FAIL and exit code 1)
// rather than trapping, which would show the macOS "quit unexpectedly" dialog.
struct DriverCheckFailure: Error, CustomStringConvertible { let description: String }
func check(_ condition: Bool, _ message: @autoclosure () -> String) throws { if !condition { throw DriverCheckFailure(description: message()) } }

struct WriteBackTests {
    @MainActor static func run(_ v: Viewer) async throws {
        let grid=v.newDocument(kind:"grid",title:"Write-back fixture",url:v.root.appendingPathComponent("Grid/index.html"))
        defer {v.remove(grid)}
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(grid,"({ok:!!window.statsDirectGrid})"))?["ok"] as? Bool == true}
        _=try await BetaFeedbackTests.asyncJavaScript(grid,"await statsDirectGrid.loadWorkbook({name:'Write back',sheets:[{name:'Doses',columns:2,rows:5,headerRow:true,cells:[['dose','1','2','4','8'],['note','a','b','c','d']].flatMap((values,col)=>values.map((text,row)=>({col,row,text,kind:row&&!col?'number':'text'})))}]});return {ok:true};")
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(grid,"({ok:!!document.querySelector('canvas')&&statsDirectGrid.analysisSource().columns.length===2})"))?["ok"] as? Bool == true}
        // Select the dose column in the real grid; the operation consumes that
        // selection immediately and uses its default output placement.
        // The grid takes the header click once it has laid out and attached its pointer handling, which the synthetic events can
        // precede: the click is repeated until the selection shows, rather than read once in the events' own turn.
        var headerSelected=false
        for _ in 0..<40 where !headerSelected {
            _=try await BetaFeedbackTests.asyncJavaScript(grid,"""
            const b=document.querySelector('canvas').getBoundingClientRect(),x=b.x+48+89,y=b.y+18;
            for(const [type,buttons] of [['mousemove',0],['mousedown',1],['mouseup',0]]){
              document.elementFromPoint(x,y).dispatchEvent(new MouseEvent(type,{bubbles:true,clientX:x,clientY:y,button:0,buttons}));
              await new Promise(r=>setTimeout(r,60));
            }
            await new Promise(r=>setTimeout(r,200));
            return {ok:true};
            """)
            headerSelected=(try? await v.learningJavaScript(grid,"({ok:JSON.stringify(statsDirectGrid.analysisSource().selection)==='[0]'})"))?["ok"] as? Bool == true
        }
        try check(headerSelected,"the dose column is selected by a click on its header")
        let form=v.newDocument(kind:"operation",title:"Log transform fixture",url:v.root.appendingPathComponent("Grid/operation.html"))
        defer {v.remove(form)}
        form.operationSourceID=grid.id
        try await ProviderLearningTests.wait {form.operationReady && form.operationSourceSnapshot != nil}
        _=try await v.learningJavaScript(form,"(()=>{const update=statsDirectOperation.update;statsDirectOperation.update=s=>{window.wbState=s;update(s);};return {ok:true};})()")
        form.operationName="TransformLog";v.startOperation(form)
        try await ProviderLearningTests.wait {form.completedJobID != nil}
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(grid,"({ok:statsDirectGrid.csvData().split(/\\r?\\n/)[0].split(',').length===3})"))?["ok"] as? Bool == true}
        let csv=(try await v.learningJavaScript(grid,"({csv:statsDirectGrid.csvData()})"))["csv"] as! String
        let lines=csv.components(separatedBy:.newlines).filter{!$0.isEmpty}.map{$0.split(separator:",",omittingEmptySubsequences:false).map(String.init)}
        try check(lines[0][0]=="dose" && lines[0][2]=="note" && lines[0][1].lowercased().contains("dose"), "titles \(lines[0])")
        try check(lines[1][1]=="0" && lines[4][1].hasPrefix("2.0794") && lines[1][2]=="a", "values \(lines[1]) \(lines[4])")
        let selected=try await v.learningJavaScript(grid,"({range:statsDirectGrid.analysisSource().range})")
        try check((selected["range"] as? [String:Any])?["last"] as? Int==5, "selection \(selected)")
        _=try await v.learningJavaScript(grid,"({ok:(statsDirectGrid.undo(),true)})")
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(grid,"({ok:statsDirectGrid.csvData().split(/\\r?\\n/)[0]==='dose,note'})"))?["ok"] as? Bool == true}
        print("PASS: native transform output written into the source worksheet after the selected column, moving the note column along, selected, and undone in one step")

        // Undo goes through the edits of the whole workbook, as on Windows: a worksheet that changes behind the one shown comes to the front.
        let two=v.newDocument(kind:"grid",title:"Undo fixture",url:v.root.appendingPathComponent("Grid/index.html"))
        defer {v.remove(two)}
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(two,"({ok:!!window.statsDirectGrid})"))?["ok"] as? Bool == true}
        _=try await BetaFeedbackTests.asyncJavaScript(two,"await statsDirectGrid.loadWorkbook({name:'Undo',sheets:['First','Second'].map(name=>({name,columns:1,rows:3,headerRow:true,cells:[['dose','1','2']].flatMap((values,col)=>values.map((text,row)=>({col,row,text})))}))});return {ok:true};")
        let shown="({name:document.querySelector('.sheetbar [aria-selected=true]')?.textContent??'',text:statsDirectGrid.csvData().split(/\\r?\\n/)[1],message:document.body.innerText})"
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(two,shown))?["name"] as? String=="First"}
        _=try await v.learningJavaScript(two,"({ok:(statsDirectGrid.setCellText({col:0,row:1,text:'11'}),true)})")
        _=try await v.learningJavaScript(two,"({ok:([...document.querySelectorAll('.sheetbar button')][1].click(),true)})")
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(two,shown))?["name"] as? String=="Second"}
        _=try await v.learningJavaScript(two,"({ok:(statsDirectGrid.setCellText({col:0,row:1,text:'22'}),true)})")
        @MainActor func step(_ command:String,_ name:String,_ text:String) async throws {
            _=try await v.learningJavaScript(two,"({ok:(statsDirectGrid.\(command)(),true)})")
            try await ProviderLearningTests.wait {let now=try? await v.learningJavaScript(two,shown);return now?["name"] as? String==name && now?["text"] as? String==text}
        }
        // The data change at once, and the page draws its line a moment later: on 26 December 2026 a hosted run read the page in between.
        @MainActor func says(_ line:String) async throws -> Bool {
            for _ in 0..<50 {
                if ((try? await v.learningJavaScript(two,shown))?["message"] as? String)?.contains(line)==true {return true}
                try await Task.sleep(nanoseconds:100_000_000)
            }
            return false
        }
        try await step("undo","Second","1")
        let here=try await says("Undone in worksheet Second")
        try check(here,"an Undo in the worksheet on show is named too")
        try await step("undo","First","1")
        let told=try await says("Undone in worksheet First")
        try check(told,"the worksheet that changed is named")
        try await step("redo","First","11");try await step("redo","Second","22")
        print("PASS: Undo and Redo go through the edits of both worksheets, the latest first, and show the worksheet that changes")

        let path=URL(fileURLWithPath:FileManager.default.currentDirectoryPath).appendingPathComponent(".build/feedback-native/column-insert.xlsx")
        v.openExcelURL(path)
        let formatted=try await ExcelImportTests.loaded(v,path)
        defer {v.remove(formatted)}
        try await ProviderLearningTests.wait {(try? await v.learningJavaScript(formatted,"({ok:statsDirectGrid.csvData().startsWith('dose,double')})"))?["ok"] as? Bool == true}
        @MainActor func write(_ placement:String,_ columns:[Int]) async throws -> Any {
            let request:[String:Any]=["frames":[["columns":1,"rows":2,"lengths":[1],"cells":[["col":0,"row":0,"text":"output"],["col":0,"row":1,"text":"7","kind":"number"]]]],"placement":placement,"range":["columns":columns]]
            return try await withCheckedThrowingContinuation { continuation in v.writeAnalysisFrames(request,to:formatted) {continuation.resume(with:$0)} }
        }
        // The file's formulas have no saved results. StatsDirect works them out, and again after each change, so a reading waits for them.
        @MainActor func worksheetText(_ fault:String,_ holds:(String)->Bool) async throws -> String {
            var text=""
            do {
                try await ProviderLearningTests.wait {
                    let read=try? await v.learningJavaScript(formatted,"({csv:statsDirectGrid.csvData()})")
                    text=read?["csv"] as? String ?? ""
                    return holds(text)
                }
            } catch {throw DriverCheckFailure(description:"\(fault): \(text)")}
            return text
        }
        _=try await write("FirstColumn",[])
        let moved=try await worksheetText("Formatted column movement") {$0.hasPrefix("output,dose,double,,,,,,,,\r\n7,2,4,") && $0.contains(",keep,,,,4,8\r\n")}
        _=try await write("AfterSelection",[1])
        _=try await worksheetText("Insertion inside an Excel table was blocked") {$0.hasPrefix("output,dose,output,double,") && $0.contains("\r\n7,2,7,4,")}
        _=try await v.learningJavaScript(formatted,"({ok:(statsDirectGrid.undo(),true)})")
        _=try await write("AfterSelection",[5])
        _=try await worksheetText("Insertion inside a merged heading was blocked") {$0.hasPrefix("output,dose,double,,,,output,") && $0.contains("\r\n7,2,4,,,,7,")}
        _=try await v.learningJavaScript(formatted,"({ok:(statsDirectGrid.undo(),true)})")
        do {_=try await write("AfterSelection",[9]); throw DriverCheckFailure(description:"An insertion split an array formula")}
        catch let error as DriverCheckFailure {throw error}
        catch {try check(error.localizedDescription.contains("array formula"),"Unexpected refusal: \(error)")}
        _=try await worksheetText("Refusal changed the worksheet, which held \(moved)") {$0==moved}
        _=try await v.learningJavaScript(formatted,"({ok:(statsDirectGrid.undo(),true)})")
        _=try await worksheetText("Undo did not restore formatted workbook") {$0.hasPrefix("dose,double,") && $0.contains("\r\n2,4,")}
        let stale=try await v.learningJavaScript(formatted,"(()=>{const p=statsDirectGrid.prepareWriteFrames({frames:[{columns:1,lengths:[1],cells:[{col:0,row:1,text:'9'}]}],placement:'FirstColumn'});statsDirectGrid.redo();try{statsDirectGrid.writeFrames({token:p.token});return {refused:false};}catch(e){return {refused:e.message.includes('changed while checking')};}})()")
        try check(stale["refused"] as? Bool == true,"A stale insertion plan was committed")
        print("PASS: native file-backed insertion preflight with table and merged-heading expansion, names/formulas/formatting, array refusal before mutation, and undo")
    }
}
