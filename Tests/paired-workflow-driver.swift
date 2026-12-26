import Cocoa
import WebKit

@main struct PairedWorkflowTests {
    @MainActor static func check(_ ok: Bool, _ text: String) throws {
        guard ok else { throw NSError(domain:"PairedWorkflow",code:1,userInfo:[NSLocalizedDescriptionKey:text]) }
        print("PASS: " + text); fflush(stdout)
    }
    @MainActor static func wait(_ condition: () async throws -> Bool) async throws {
        let end=Date().addingTimeInterval(30)
        while Date()<end {
            if try await condition() { return }
            try await Task.sleep(nanoseconds:100_000_000)
        }
        throw NSError(domain:"PairedWorkflow",code:2,userInfo:[NSLocalizedDescriptionKey:"Timed out waiting for paired form or report"])
    }
    @MainActor static func js(_ doc: Document, _ script: String) async throws -> Any? {
        try await doc.web.evaluateJavaScript(script)
    }
    @MainActor static func isTrue(_ doc: Document, _ script: String) async throws -> Bool {
        try await js(doc,script) as? Bool == true
    }
    @MainActor static func menuItem(_ menu: NSMenu) -> NSMenuItem? {
        for item in menu.items {
            if item.representedObject as? String == "TPaired" { return item }
            if let sub=item.submenu,let found=menuItem(sub) { return found }
        }
        return nil
    }
    @MainActor static func main() {
        let app=NSApplication.shared;app.setActivationPolicy(.regular)
        UserDefaults.standard.set(false,forKey:"automaticUpdateChecks")
        UserDefaults.standard.set(["use-default-ci":true,"default-ci":"95","selectGroupsByIdentifier":false],forKey:"analysisDefaults")
        let viewer=Viewer();app.delegate=viewer
        DispatchQueue.main.asyncAfter(deadline:.now()+0.5) {
            Task { @MainActor in
                do { try await run(viewer); print("PASS: paired workflow checks completed");fflush(stdout) }
                catch { print("FAIL: \(error)");fflush(stdout);exit(1) }
                viewer.closeApproved=true;app.terminate(nil)
            }
        }
        DispatchQueue.global().asyncAfter(deadline:.now()+180) { print("FAIL: paired workflow timed out");fflush(stdout);exit(1) }
        app.run()
    }
    @MainActor static func run(_ v: Viewer) async throws {
        v.window.setContentSize(NSSize(width:1180,height:850))
        // Settle AppKit's split/tab layout before synthetic canvas gestures.
        v.window.contentView?.layoutSubtreeIfNeeded()
        v.workspaceSplit.adjustSubviews(); v.documentSplit.adjustSubviews()
        let grid=v.newDocument(kind:"grid",title:"PEFR selection fixture",url:v.root.appendingPathComponent("Grid/index.html"))
        v.window.contentView?.layoutSubtreeIfNeeded()
        try check(grid.web.bounds.width > 0 && grid.web.bounds.height > 0, "worksheet has a visible native frame before canvas gestures")
        try await wait { !grid.web.isLoading && grid.web.url != nil }
        try await wait { try await isTrue(grid,"!!window.statsDirectGrid && !!document.querySelector('canvas')") }
        _=try await grid.web.callAsyncJavaScript("""
        const before=[312,242,340,388,296,254,391,402,290],after=[300,201,232,312,220,256,328,330,231];
        await statsDirectGrid.loadWorkbook({name:'PEFR',sheets:[{name:'Measurements',rows:100,columns:8,headerRow:true,cells:[
          {col:3,row:0,text:'PEFR Before',kind:'text'},{col:4,row:0,text:'PEFR After',kind:'text'},
          ...before.map((n,i)=>({col:3,row:i+1,text:String(n),kind:'number'})),
          ...after.map((n,i)=>({col:4,row:i+1,text:String(n),kind:'number'})),
          {col:6,row:99,text:'999',kind:'number'}]}]});
        return true;
        """,arguments:[:],in:nil,contentWorld:.page)
        // One heading drag: use actual grid event handlers, not an analysis fixture.
        func select(_ first:Int,_ last:Int,row:Int = -1) async throws {
            v.window.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps:true)
            v.tabs.selectTabViewItem(grid.item)
            v.window.contentView?.layoutSubtreeIfNeeded()
            _=try await grid.web.callAsyncJavaScript("""
            // Allow React's layout and pointer effects to commit. WKWebView may
            // suspend animation-frame callbacks in an automated app even with a
            // visible native frame; these synthetic gestures need DOM layout,
            // not an indefinitely awaited display-refresh callback. After a form or a report has closed, the page can still be changing
            // its width on a busy Mac: the drag starts when the worksheet has kept its place for a fifth of a second.
            let b,was='';
            for(let i=0,still=0;i<100 && still<4;i++){
              await new Promise(r=>setTimeout(r,50));
              b=document.querySelector('canvas').getBoundingClientRect();
              const now=[b.x,b.y,b.width,b.height].join();still=now===was?still+1:0;was=now;
            }
            if(b.width<=0 || b.height<=0)throw new Error('Canvas has no laid-out area');
            const y=b.y+(row<0?18:36+row*29+14),x=c=>b.x+48+c*178+89;
            const send=(type,c,buttons)=>document.elementFromPoint(x(c),y).dispatchEvent(new MouseEvent(type,{bubbles:true,clientX:x(c),clientY:y,button:0,buttons}));
            send('mousemove',first,0);send('mousedown',first,1);
            await new Promise(r=>setTimeout(r,65));
            for(let i=1;i<=8;i++){send('mousemove',first+(last-first)*i/8,1);await new Promise(r=>setTimeout(r,30));}
            send('mouseup',last,0);return true;
            """,arguments:["first":first,"last":last,"row":row],in:nil,contentWorld:.page)
            if row < 0 {
                let expected=Array(min(first,last)...max(first,last))
                do {
                    try await wait {
                        try await js(grid,"statsDirectGrid.analysisSource().selection") as? [Int] == expected
                    }
                } catch {
                    let found=try await js(grid,"JSON.stringify([statsDirectGrid.analysisSource().selection,document.querySelector('canvas').getBoundingClientRect()])")
                    print("NOTE: the drag over columns \(expected) selected \(found ?? "nothing")")
                    throw error
                }
            }
        }
        func open() async throws -> Document {
            v.analysisSourceID=grid.id
            let item=menuItem(NSApp.mainMenu!)!
            try check(item.menu?.title == "Parametric","paired t test is selected through the Parametric menu")
            try check(NSApp.sendAction(item.action!,to:item.target,from:item),"menu selection starts the paired-test form")
            let doc=v.active!
            try await wait { try await isTrue(doc,"!!document.querySelector('.paired-inputs button[type=submit]')") }
            _=try await js(doc,"const original=statsDirectOperation.update;statsDirectOperation.update=s=>{window.pairedState=s;original(s);};true")
            return doc
        }
        func run(_ doc:Document,agreement:Bool) async throws -> Document {
            if agreement { _=try await js(doc,"document.querySelector('input[name=paired-agreement]').click();true") }
            try check(try await isTrue(doc,"document.querySelector('.paired-inputs button[type=submit]').textContent==='Run' && !document.body.innerText.includes('Continue →')"),"one Run button; no data-confirmation step")
            _=try await js(doc,"document.querySelector('.paired-inputs button[type=submit]').click();true")
            try await wait { doc.completedJobID != nil && v.active?.reportEntries?.isEmpty == false }
            try check(try await isTrue(doc,"pairedState.state==='complete'"),"one Run completes the original engine operation without another prompt")
            return v.active!
        }
        try await select(3,4)
        try check(try await isTrue(grid,"JSON.stringify(statsDirectGrid.analysisSource().selection)==='[3,4]'"),"one drag selects both original measurement columns")
        let paired=try await open()
        try check(try await isTrue(paired,"document.querySelector('.paired-inputs').innerText.includes('PEFR Before → PEFR After') && document.querySelector('.paired-inputs').innerText.includes('rows 2–10')"),"selected labels and only the nine used pairs are ready on opening")
        let report=try await run(paired,agreement:true)
        let body=report.reportEntries!.last!.body
        try check(body.contains("56.111111") && body.contains("29.842662") && body.contains("82.37956"),"PEFR mean difference and 95% confidence limits match the Windows example")
        let points=try NSRegularExpression(pattern:"<ellipse\\b").numberOfMatches(in:body,range:NSRange(body.startIndex...,in:body))
        try check(body.contains("<svg") && points==9 && body.contains("123.090887"),"agreement chart is SVG with all nine pairs and the original limits")
        try check(try await isTrue(paired,"pairedState.history.find(h=>h.name==='gamma').value===95 && pairedState.history.find(h=>h.name==='doAgreement').value===true && pairedState.history.find(h=>h.name==='data').value.columns.every(c=>c.values.length===9)"),"default 95%, checked agreement and exact selected data reach the engine history")

        let plain=try await open(),same=try await run(plain,agreement:false)
        try check(same===report && report.reportEntries!.count==2 && !report.reportEntries!.last!.body.contains("<svg"),"unchecked agreement uses the same single Run and appends to the active report without a chart")

        try await select(3,3)
        let one=try await open()
        try check(try await isTrue(one,"document.querySelector('input[name=paired-agreement]').disabled"),"one selected differences column disables the unavailable agreement option")
        _=try await run(one,agreement:false)
        try check(report.reportEntries!.count==3,"one-column differences retain their one-Run analysis")

        try await select(2,4)
        let wide=try await open()
        try check(try await isTrue(wide,"document.querySelectorAll('.column-chooser input:checked').length===0 && !!document.querySelector('.column-chooser')"),"a wider selection is not silently cropped to two columns")
        v.remove(wide)

        try await select(3,4)
        let change=try await open()
        _=try await js(change,"Array.from(document.querySelectorAll('button')).find(b=>b.textContent==='Change data…').click();true")
        try await wait { try await isTrue(change,"!!document.querySelector('.column-chooser')") }
        try check(try await isTrue(change,"document.querySelectorAll('.column-chooser input:checked').length===2 && !!document.querySelector('input[name=paired-agreement]')"),"optional Change data retains both columns and agreement on the same form")
        _=try await js(change,"document.querySelector('.cancel button').click();true")
        try await wait { try await isTrue(change,"window.pairedState?.state==='cancelled'") }
        try check(report.reportEntries!.count==3,"cancelling the combined form produces no report")

        UserDefaults.standard.set(["use-default-ci":true,"default-ci":"99","selectGroupsByIdentifier":false],forKey:"analysisDefaults")
        let custom=try await open()
        _=try await run(custom,agreement:true)
        try check(try await isTrue(custom,"pairedState.history.find(h=>h.name==='gamma').value===99"),"the saved confidence level is honored without another click")

        UserDefaults.standard.set(["use-default-ci":false,"default-ci":"95","selectGroupsByIdentifier":false],forKey:"analysisDefaults")
        let explicit=try await open()
        _=try await js(explicit,"document.querySelector('input[name=paired-agreement]').click();document.querySelector('.paired-inputs button[type=submit]').click();true")
        try await wait { try await isTrue(explicit,"window.pairedState?.prompt?.kind==='confidence' && !!document.querySelector('form input[type=number]')") }
        _=try await js(explicit,"document.querySelector('form').requestSubmit();true")
        try await wait { explicit.completedJobID != nil }
        try check(try await isTrue(explicit,"pairedState.history.find(h=>h.name==='doAgreement').value===true"),"deliberately requesting confidence each time keeps the agreement choice across that prompt")

        UserDefaults.standard.set(["use-default-ci":true,"default-ci":"95","selectGroupsByIdentifier":false],forKey:"analysisDefaults")
        let before = [12.1,9.4,15.8,7.3,11.6,14.2,8.9,13.5,10.7,16.4]
        let after = [10.3,9.9,12.4,8.1,9.2,13.6,7.5,11.8,10.1,13.0]
        v.tabs.selectTabViewItem(grid.item)
        _ = try await grid.web.callAsyncJavaScript("""
        await statsDirectGrid.loadWorkbook({name:'Offset',sheets:[{name:'NoTitles',rows:30,columns:2,headerRow:false,cells:[
          ...before.map((n,i)=>({col:0,row:i,text:String(n),kind:'number'})),
          ...after.map((n,i)=>({col:1,row:11+i,text:String(n),kind:'number'})),
          {col:0,row:10,text:'9001',kind:'number'},{col:1,row:10,text:'#REF!',kind:'error'}]}]});
        return true;
        """, arguments:["before":before,"after":after], in:nil, contentWorld:.page)
        func chooseOffset(_ reversed: Bool) async throws {
            let a = "{x:0,y:0,width:1,height:10}"
            let b = "{x:1,y:11,width:1,height:10}"
            let first = reversed ? b : a
            let last = reversed ? a : b
            _ = try await js(grid,"statsDirectGrid.selectCells({...\(last), stack:[\(first)]});true")
        }
        try await chooseOffset(false)
        let offset = try await open()
        try await wait {
            try await isTrue(offset,"Array.from(document.querySelectorAll('.worksheet-slice legend'), e=>e.textContent).join('|')==='1. A1:A10|2. B12:B21'")
        }
        let offsetReport = try await run(offset,agreement:true)
        let offsetBody = offsetReport.reportEntries!.last!.body
        try check(offsetBody.contains("1.4") && offsetBody.contains("0.361158") && offsetBody.contains("4.246262"),"offset pairs give the Windows estimate, confidence and agreement limits")
        try check(try await isTrue(offset,"JSON.stringify(pairedState.history.find(h=>h.name==='data').value.slices.map(x=>[x.column,x.firstRow,x.lastRow]))==='[[0,1,10],[1,12,21]]'"),"the real engine history retains both ordered spans and excludes the gap")

        let refreshed = try await open()
        v.tabs.selectTabViewItem(grid.item)
        try await chooseOffset(true)
        v.tabs.selectTabViewItem(refreshed.item)
        _ = try await js(refreshed,"Array.from(document.querySelectorAll('button')).find(b=>b.textContent==='Refresh worksheet').click();true")
        try await wait {
            try await isTrue(refreshed,"Array.from(document.querySelectorAll('.worksheet-slice legend'), e=>e.textContent).join('|')==='1. B12:B21|2. A1:A10'")
        }
        let reversedReport = try await run(refreshed,agreement:false)
        try check(reversedReport.reportEntries!.last!.body.contains("−1.4") || reversedReport.reportEntries!.last!.body.contains("-1.4"),"Refreshing an open form preserves the reverse order and changes the sign")
        // Same fixture and reference values as the signed Windows unequal-range walkthrough.
        for reverse in [false, true] {
            v.tabs.selectTabViewItem(grid.item)
            let a = "{x:0,y:0,width:1,height:10}", b = "{x:1,y:11,width:1,height:9}"
            _ = try await js(grid,"statsDirectGrid.selectCells({...\(reverse ? a : b),stack:[\(reverse ? b : a)]});true")
            let form = try await open()
            func offer() async throws {
                _ = try await js(form,"document.querySelector('.paired-inputs button[type=submit]').click();true")
                try await wait { try await isTrue(form,"document.querySelector('[role=alertdialog] #padding-warning')?.textContent === 'Warning: unequal length columns. If you select OK then the jagged ends of columns will be padded with missing data.'") }
            }
            try await offer()
            let resultCount = report.reportEntries!.count
            _ = try await js(form,"Array.from(document.querySelectorAll('[role=alertdialog] button')).find(b=>b.textContent==='Cancel').click();true")
            try await wait { try await isTrue(form,"!!pairedState.prompt?.error && document.querySelectorAll('.worksheet-slice').length===2") }
            try check(form.completedJobID == nil && report.reportEntries!.count == resultCount,"Cancel keeps both ranges editable and produces no result")
            try check(try await isTrue(form,"!!document.querySelector('.paired-inputs h2 + p.error')?.textContent"),"after Cancel the form says why it asks again")
            func lastRow(_ row: Int) async throws {
                _ = try await js(form,"{const i=document.querySelectorAll('.worksheet-slice')[\(reverse ? 0 : 1)].querySelectorAll('input[type=number]')[1];Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(i,'\(row)');i.dispatchEvent(new Event('input',{bubbles:true}));}true")
            }
            try await lastRow(19)
            try await wait { try await isTrue(form,"!document.querySelector('.paired-inputs h2 + p.error')") }
            try await lastRow(20)
            try await wait { try await isTrue(form,"Array.from(document.querySelectorAll('.worksheet-slice')).some(s=>s.querySelectorAll('input[type=number]')[1]?.value==='20')") }
            try check(try await isTrue(form,"!document.querySelector('.paired-inputs h2 + p.error')"),"a changed range hides the earlier reason, which stays hidden until the engine gives another")
            try await offer()
            _ = try await js(form,"Array.from(document.querySelectorAll('[role=alertdialog] button')).find(b=>b.textContent==='OK').click();true")
            try await wait { form.completedJobID != nil && v.active?.reportEntries?.count == resultCount+1 }
            let output = report.reportEntries!.last!.body.replacingOccurrences(of:"−",with:"-")
            let expected = reverse ? ["-1.177778","-2.213897","-0.141659"] : ["1.177778","0.141659","2.213897"]
            try check(expected.allSatisfy(output.contains),"accepting missing padding gives the signed Windows mean and 95% interval in the selected order")
            try check(try await isTrue(form,"JSON.parse(pairedState.record).inputs.find(i=>i.name==='data').kind==='entered'"),"the recorded sample uses held values for the padded frame")
        }
    }
}
