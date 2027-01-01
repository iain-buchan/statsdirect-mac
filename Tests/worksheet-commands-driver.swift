import Cocoa
import WebKit

extension AnalysisWorkflowTests {
    // Real menus, the focused document, the workbook bridge and a private pasteboard.
    // No print jobs, provider calls, changes to Excel or reader preferences.
    @MainActor static func worksheetCommands(_ viewer: Viewer) async throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory:true)
        try FileManager.default.createDirectory(at:directory, withIntermediateDirectories:false)
        defer { try? FileManager.default.removeItem(at:directory) }
        let privateBoard = NSPasteboard.withUniqueName(), original = viewer.worksheetPasteboard
        viewer.worksheetPasteboard = privateBoard
        defer { viewer.worksheetPasteboard = original; privateBoard.releaseGlobally() }
        viewer.window.setContentSize(NSSize(width:1120,height:810))
        viewer.window.makeKeyAndOrderFront(nil)
        let grid = viewer.newDocument(kind:"grid",title:"Worksheet controls",url:viewer.root.appendingPathComponent("Grid/index.html"))
        defer { if viewer.documents.contains(where:{$0 === grid}) { viewer.remove(grid) } }
        try await wait { try await yes(grid, "!!window.statsDirectGrid") }
        _ = try await grid.web.callAsyncJavaScript("""
        await statsDirectGrid.loadWorkbook({name:'Commands', sheets:[{name:'Study',rows:100,columns:5,headerRow:true,cells:[
          {col:0,row:0,text:'Score',kind:'text'}, {col:1,row:0,text:'Identifier',kind:'text'},
          ...[30,777,10,20].map((v,i)=>({col:0,row:i+1,text:String(v),kind:'number'})),
          ...['a','hidden sentinel','b','c'].map((v,i)=>({col:1,row:i+1,text:v,kind:'text'}))
        ]}]}); return true
        """,arguments:[:],in:nil,contentWorld:.page)
        try await wait { try await yes(grid, "!!document.querySelector('.canvas canvas')") }
        func select(_ x:Int,_ y:Int,_ width:Int = 1,_ height:Int = 1) async throws {
            _ = try await grid.web.callAsyncJavaScript("""
            statsDirectGrid.selectCells({x,y,width,height})
            await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)))
            return true
            """,arguments:["x":x,"y":y,"width":width,"height":height],in:nil,contentWorld:.page)
        }
        func explain(_ wanted: String) async {
            let note = try? await js(grid,"document.querySelector('footer [role=status]').textContent") as? String
            print("WORKSHEET: waited for \(wanted). State \(grid.worksheetMenuState). Note: \(note ?? "none"). Status: \(viewer.status.stringValue)")
        }
        func run(_ command: String) async throws {
            func find(_ menu: NSMenu?) -> NSMenuItem? {
                for entry in menu?.items ?? [] {
                    if let data=entry.representedObject as? [String:String], data["command"] == command { return entry }
                    if let nested = find(entry.submenu) { return nested }
                }
                return nil
            }
            guard let entry = find(NSApp.mainMenu?.items.first(where: { $0.submenu?.title == "Worksheet" })?.submenu),
                  let action = entry.action else { throw NSError(domain:"Missing worksheet menu item " + command,code:1) }
            do { try await wait { viewer.validateMenuItem(entry) } }
            catch { await explain("the menu item " + command); throw error }
            try check(NSApp.sendAction(action,to:entry.target,from:entry), "native Worksheet menu dispatches " + command)
        }
        func flag(_ key: String,_ expected: Bool) async throws {
            do { try await wait { grid.worksheetMenuState[key] as? Bool == expected } }
            catch { await explain("\(key) = \(expected)"); throw error }
        }
        func values(_ expected: String) async throws {
            try await wait { try await yes(grid,"statsDirectGrid.columnValues({columns:[0],first:2,last:5}).columns[0].values.join(',')==='\(expected)'") }
        }
        func dismiss(_ name: String) async throws {
            try await wait { try await yes(grid,"document.querySelector('.worksheet-dialog[open] h2')?.textContent==='\(name)'") }
            try check(try await yes(grid,"document.querySelector('.worksheet-dialog[open]').getAttribute('aria-labelledby')==='worksheet-dialog-title'"), name + " has an accessible name")
            _ = try await js(grid,"document.querySelector('.worksheet-dialog[open] .dialog-actions button[type=button]').click();true")
            try await wait { try await yes(grid,"!document.querySelector('.worksheet-dialog[open]')") }
        }
        // AppKit reads the clipboard after the page posts Paste. Move the
        // cursor synchronously and make sure neither cell gets overwritten.
        privateBoard.clearContents()
        try check(privateBoard.setString("4242",forType:.string), "private test clipboard prepared")
        try await select(0,1)
        _ = try await js(grid, """
            statsDirectGrid.editCommand('paste');
            statsDirectGrid.selectCells({x:0,y:3,width:1,height:1});true
            """)
        try await wait { try await yes(grid, "document.querySelector('footer [role=status]').textContent.includes('selection changed')") }
        try await values("30,777,10,20")
        try check(true,"stale Paste leaves both targets intact")
        _ = try await js(grid,"statsDirectGrid.editCommand('paste')")
        try await values("30,777,4242,20")
        _ = try await js(grid,"statsDirectGrid.undo();true")
        try await values("30,777,10,20")
        try check(true,"fresh Paste and Undo work on the requested cell")
        try await select(1,1)
        let save = NSMenuItem(title:"Save",action:#selector(Viewer.saveDocument),keyEquivalent:"s")
        grid.csvSaveName = "Study.csv"
        try check(viewer.validateMenuItem(save) && save.title == "Save CSV or TSV…", "ordinary CSV save names the data format")
        try await run("hideColumns")
        try await flag("hiddenColumns",true)
        try check(viewer.validateMenuItem(save) && save.title == "Save Excel…", "a layout edit offers Excel so a CSV save cannot lose the hidden column")
        grid.csvSaveName = nil
        try await select(0,1,3,4)
        _ = try await js(grid,"statsDirectGrid.editCommand('copy');true")
        try await wait { try await yes(grid,"document.querySelector('footer [role=status]').textContent.includes('1 hidden column')") }
        let withID = privateBoard.string(forType:.string) ?? ""
        try check(withID.contains("777\thidden sentinel\t"), "Copy keeps the hidden ID with its score and reports the column")
        // Starting from an active native text field must not strand the keyboard there.
        let draft = NSTextField(string:"Keep this draft")
        draft.frame = NSRect(x:8,y:8,width:160,height:24)
        viewer.window.contentView?.addSubview(draft)
        defer { draft.removeFromSuperview() }
        try check(viewer.window.makeFirstResponder(draft) && draft.currentEditor() != nil, "a native draft has the keyboard before Sort")
        try await run("sort")
        try await flag("dialogOpen",true)
        try check(try await yes(grid,"document.querySelector('#worksheet-explanation').textContent.includes('Hidden columns')"),
                  "Sort explains which hidden identifier columns will move")
        try await wait { try await yes(grid,"!!document.activeElement?.closest('.worksheet-dialog[open]')") }
        let focused = try await yes(grid,"document.hasFocus()")
        try check(focused && draft.currentEditor() == nil, "Sort takes the keyboard even when a native field had focus")
        for type: NSEvent.EventType in [.keyDown, .keyUp] {
            guard let escape = NSEvent.keyEvent(with:type,location:.zero,modifierFlags:[],timestamp:ProcessInfo.processInfo.systemUptime,
                windowNumber:viewer.window.windowNumber,context:nil,characters:"\u{1B}",charactersIgnoringModifiers:"\u{1B}",
                isARepeat:false,keyCode:53) else { throw NSError(domain:"Cannot create Escape event",code:1) }
            viewer.window.sendEvent(escape)
        }
        try await flag("dialogOpen",false)
        try check(draft.stringValue == "Keep this draft", "Escape cancels Sort and preserves the native draft")
        draft.removeFromSuperview()
        try await run("sort")
        try await flag("dialogOpen",true)
        try await dismiss("Sort")
        try await flag("dialogOpen",false)
        try await values("30,777,10,20")
        try check(true,"cancelling leaves the original data with its hidden identifiers")
        try await select(2,1,1,4)
        try await run("sort")
        try await flag("dialogOpen",true)
        try check(try await yes(grid,"document.querySelector('#worksheet-explanation').textContent.includes('Column B is hidden and outside this block, so its values will not move with the rows.')"),
                  "Sort names a hidden column that would stay behind")
        try await dismiss("Sort")
        try await flag("dialogOpen",false)
        try await run("unhideColumns")
        try await flag("hiddenColumns",false)
        try await select(0,2)
        try await run("hideRows")
        try await flag("hiddenRows",true)
        try await values("30,10,20")
        let overview = ScriptAIContext.structure(try await viewer.learningJavaScript(grid,"statsDirectGrid.tutorInfo()"))
        let sent = (overview["sheets"] as? [[String:Any]])?.first ?? [:]
        try check(sent["hidden"] as? String == "Row 3 is hidden. Reads leave out hidden rows and columns, as StatsDirect's analyses do."
                    && sent["lastDataRow"] as? Int == 5,
                  "the overview for AI Assist names the hidden row and says that reads leave it out")
        try await select(0,0,2,5)
        _ = try await js(grid,"statsDirectGrid.editCommand('copy');true")
        try await wait { privateBoard.string(forType:.string)?.contains("777\thidden sentinel") == true }
        try await wait { try await yes(grid,"document.querySelector('footer [role=status]').textContent.includes('1 hidden row')") }
        try check(true,"explicit Copy includes a row hidden by hand and reports its count")
        try await run("copyR")
        try await wait { privateBoard.string(forType:.string)?.contains("copied.data <- worksheet_data") == true }
        let code = privateBoard.string(forType:.string) ?? ""
        try check(!code.contains("777") && !code.contains("hidden sentinel") && code.contains("Score"),
                  "R clipboard uses the visible selection only")
        try await run("sort")
        try await flag("dialogOpen",true)
        try check(try await yes(grid,"document.querySelector('#worksheet-explanation').textContent.startsWith('Row 3 is hidden, so this block cannot be sorted.') && document.querySelector('.worksheet-dialog button[type=submit]').disabled"),
                  "Sort names a row hidden by hand and waits until it is shown")
        try check(!viewer.sheetCommandEnabled("sortCopy",grid) && !viewer.sheetCommandEnabled("freezePanes",grid)
                  && !viewer.sheetCommandEnabled("goToCell",grid), "Sort keeps other worksheet commands inactive until dismissed")
        try await dismiss("Sort")
        try await flag("dialogOpen",false)
        try check(viewer.sheetCommandEnabled("sortCopy",grid) && viewer.sheetCommandEnabled("goToCell",grid),
                  "dismissing Sort restores eligible commands")
        try await run("formatCells")
        try await dismiss("Format Cells")
        try await run("sheetSettings")
        try await dismiss("Sheet Settings")
        try await select(1,1)
        try await run("insertComment")
        try await dismiss("Insert Comment")
        try await run("freezePanes")
        try await flag("frozen",true)
        try await run("lockSheet")
        try await flag("locked",true)
        try check(!viewer.sheetCommandEnabled("formatCells",grid) && !viewer.sheetCommandEnabled("deleteRow",grid) &&
                  viewer.sheetCommandEnabled("describe",grid), "locked sheet remains analysable and refuses edits")
        let lockNote = "[...document.querySelectorAll('.formula-note')].some(n=>n.textContent==='This worksheet is locked, so its cells cannot be changed. To edit it, turn off Lock Sheet in the Worksheet menu.')"
        try check(try await yes(grid,lockNote), "a locked worksheet says so and how to unlock it")
        try await run("lockSheet")
        try await flag("locked",false)
        try check(try await yes(grid,"!("+lockNote+")"), "the note goes when the worksheet is unlocked")
        try await select(0,1,2,4)
        try await run("unhideRows")
        try await flag("hiddenRows",false)
        let start=grid.gridVersion
        try await run("sort")
        try await flag("dialogOpen",true)
        try await wait { try await yes(grid,"document.querySelector('.worksheet-dialog button[type=submit]')?.disabled===false") }
        _ = try await js(grid,"document.querySelector('.worksheet-dialog button[type=submit]').click();true")
        try await flag("dialogOpen",false)
        try await wait { grid.gridVersion > start }
        try await values("10,20,30,777")
        try check(try await yes(grid,"statsDirectGrid.columnValues({columns:[1],first:2,last:5}).columns[0].values.join(',')==='b,c,a,hidden sentinel'"),
                  "one-block sort keeps each identifier with its observation")
        _ = try await js(grid,"statsDirectGrid.undo();true")
        try await values("30,777,10,20")
        _ = try await js(grid,"statsDirectGrid.redo();true")
        try await values("10,20,30,777")
        try await select(0,2)
        try await run("hideRows")
        try await values("10,30,777")
        try await select(0,0,2,5)
        let filtered = try await yes(grid,"statsDirectGrid.worksheetCommand('autoFilter',{column:0,mode:'equals',query:'30',header:true}).ok")
        try check(filtered, "apply a filter across a manually hidden observation")
        try await flag("filtered",true)
        try await values("30")
        _ = try await js(grid,"statsDirectGrid.selectColumns([[0,2]]);true")
        try await wait { try await yes(grid,"statsDirectGrid.copyText()==='Score\\tIdentifier\\n20\\tc\\n30\\ta'") }
        _ = try await js(grid,"statsDirectGrid.editCommand('copy');true")
        try await wait { privateBoard.string(forType:.string) == "Score\tIdentifier\n20\tc\n30\ta" }
        try check(true,"heading Copy keeps the manually hidden record and skips both filter exclusions")
        _ = try await js(grid,"statsDirectGrid.editCommand('selectAll');true")
        try await wait { try await yes(grid,"statsDirectGrid.copyText().split('\\n')[0].split('\\t').length===5") }
        _ = try await js(grid,"statsDirectGrid.editCommand('copy');true")
        let allFields = "Score\tIdentifier\t\t\t\n20\tc\t\t\t\n30\ta\t\t\t"
        try await wait { privateBoard.string(forType:.string) == allFields }
        try check(true,"Select All uses the same physical records with the full sheet width")
        let target=directory.appendingPathComponent("Hidden.xlsx")
        var saved=false
        viewer.saveExcel(grid,to:target) { saved=true }
        try await wait { saved }
        viewer.remove(grid)
        viewer.openExcelURL(target)
        try await wait {
            guard let active = viewer.active, active !== grid, active.workbookID != nil, active.pendingWorkbook == nil else { return false }
            return active.worksheetMenuState["hiddenRows"] as? Bool == true
        }
        let reopened = viewer.active!
        defer { viewer.remove(reopened) }
        try check(reopened.worksheetMenuState["frozen"] as? Bool == true, "saved worksheet reopens with frozen panes and hidden row")
        try check(reopened.worksheetMenuState["filtered"] as? Bool == true, "the filter can be cleared after reopen")
        try await run("autoFilter")
        try await wait { try await yes(reopened,"statsDirectGrid.columnValues({columns:[0],first:2,last:5}).columns[0].values.join(',')==='10,30,777'") }
        try check(true,"removing the reopened filter keeps the manually hidden row")
        _ = try await js(reopened,"statsDirectGrid.selectCells({x:0,y:1,width:1,height:3});true")
        try await run("unhideRows")
        try await wait { try await yes(reopened,"statsDirectGrid.columnValues({columns:[0],first:2,last:5}).columns[0].values.join(',')==='10,20,30,777'") }
        try check(true,"unhiding after reopen shows every sorted value in order")
        _ = try await js(reopened,"statsDirectGrid.selectCells({x:0,y:1,width:1,height:1});true")
        try await run("insertRow")
        try await wait { try await yes(reopened,"statsDirectGrid.columnValues({columns:[0],first:2,last:6}).columns[0].values.join(',')===',10,20,30,777'") }
        try check(true,"native structural preflight accepted before the edit")
        _ = try await js(reopened,"statsDirectGrid.undo();true")
        try await wait { try await yes(reopened,"statsDirectGrid.columnValues({columns:[0],first:2,last:5}).columns[0].values.join(',')==='10,20,30,777'") }
        try await run("insertSheet")
        try await wait { reopened.worksheetMenuState["sheetCount"] as? Int == 2 }
        _ = try await js(reopened,"statsDirectGrid.undo();true")
        try await wait { reopened.worksheetMenuState["sheet"] as? String == "Study" }
        try check(true,"undoing tab insertion returns to the original worksheet")

        // Return carries out a command that Undo can take back. Where hidden cells change, or nothing can be undone, it cancels.
        func answer(_ command: String, with text: String? = nil, returnPresses button: String) async throws {
            try await run(command)
            try await wait { viewer.window.attachedSheet?.defaultButtonCell != nil }
            guard let sheet = viewer.window.attachedSheet else { throw NSError(domain:"No question for " + command,code:1) }
            try check(sheet.defaultButtonCell?.title == button, "Return presses \(button) for " + command)
            if let text {
                guard let editor = sheet.firstResponder as? NSTextView else { throw NSError(domain:"No field for " + command,code:1) }
                editor.selectAll(nil)
                editor.insertText(text, replacementRange:editor.selectedRange())
            }
            // A field hands Return to the default button as the app's current event, and only an event of the system's own kind
            // presses it: one made with NSEvent.keyEvent ends the typing and leaves the question open.
            for down in [true,false] {
                guard let made = CGEvent(keyboardEventSource:nil,virtualKey:36,keyDown:down), let key = NSEvent(cgEvent:made) else {
                    throw NSError(domain:"Cannot create Return event",code:1)
                }
                NSApp.postEvent(key,atStart:false)
            }
            try await wait { viewer.window.attachedSheet == nil }
        }
        func column(_ expected: String) async throws {
            try await wait { try await yes(reopened,"statsDirectGrid.columnValues({columns:[0],first:2,last:5}).columns[0].values.join(',')==='\(expected)'") }
        }
        try await answer("goToCell",with:"B3",returnPresses:"OK")
        try await wait { try await yes(reopened,"statsDirectGrid.copyText()==='c'") }
        try await answer("renameSheet",with:"Baseline",returnPresses:"OK")
        try await wait { reopened.worksheetMenuState["sheet"] as? String == "Baseline" }
        try check(true,"Return goes to the typed cell and renames the worksheet")
        _ = try await js(reopened,"statsDirectGrid.selectCells({x:0,y:2,width:1,height:1});true")
        viewer.status.stringValue = "An earlier message"
        try await run("hideRows")
        try await wait { reopened.worksheetMenuState["hiddenRows"] as? Bool == true }
        try await wait { viewer.status.stringValue.isEmpty }
        try check(true,"a completed command clears an earlier message from the status line")
        _ = try await js(reopened,"statsDirectGrid.selectCells({x:0,y:1,width:1,height:3});true")
        try await answer("fillDown",returnPresses:"Cancel")
        try await column("10,30,777")
        _ = try await js(reopened,"statsDirectGrid.undo();true")
        try await column("10,20,30,777")
        try check(true,"Return leaves hidden cells unfilled")
        // Keys pressed over a number reach the cell as they are: letters and dates once ended as 0 or as another number.
        func press(_ text: String, sign: Bool = false) async throws {
            _ = try await js(reopened,"statsDirectGrid.selectCells({x:0,y:1,width:1,height:1});true")
            // After that Undo no cell is selected, and a worksheet that gets the keyboard then selects A1 itself: A2 must be drawn first.
            try await wait { try await yes(reopened,"document.querySelector('label[for=cellValue]')?.textContent==='A2'") }
            // Go To gives the grid the focus in the next frame, and only while its cell is still the selected one: do not rely on it.
            let focused = try await yes(reopened,"(()=>{const canvas=document.querySelector('[data-testid=data-grid-canvas]');canvas.focus();return document.activeElement===canvas;})()")
            try check(focused && viewer.window.makeFirstResponder(reopened.web), "the worksheet has the keyboard for " + text)
            var typed = ""
            for character in text.map(String.init) + ["\r"] {
                for type: NSEvent.EventType in [.keyDown, .keyUp] {
                    guard let key = NSEvent.keyEvent(with:type,location:.zero,modifierFlags:[],timestamp:ProcessInfo.processInfo.systemUptime,
                        windowNumber:viewer.window.windowNumber,context:nil,characters:character,charactersIgnoringModifiers:character,
                        isARepeat:false,keyCode:character == "\r" ? 36 : 0) else { throw NSError(domain:"Cannot create a key event",code:1) }
                    viewer.window.sendEvent(key)
                }
                if character == "\r" { break }
                typed += character
                try await wait { try await yes(reopened,"document.querySelector('#portal textarea')?.value==='\(typed)'") }
                let shown = "getComputedStyle(document.querySelector('#portal .gdg-growing-entry > :not(textarea)'),'::after').content"
                try await wait { try await yes(reopened,"\(shown).includes('%')===\(sign)") }
            }
            try await wait { try await yes(reopened,"!document.querySelector('#portal textarea')") }
        }
        // 5/6/2020 is 5 June or 6 May, by the region of the Mac that runs this.
        let order = WorksheetRegion.settings()["order"] as? String ?? ""
        try check(try await yes(reopened,"window.statsDirectRegion.order==='\(order)'"), "the worksheet knows the order of dates of this Mac: " + order)
        let regions = [("en_GB","dmy",false,"£"),("en_US","mdy",false,"$"),("de_DE","dmy",true,"€"),("sv_SE","ymd",true,"kr"),("ja_JP","ymd",false,"¥")]
        for (name, order, comma, currency) in regions {
            let read = WorksheetRegion.settings(region:Locale(identifier:name),language:Locale(identifier:name))
            try check(read["order"] as? String == order && read["decimalComma"] as? Bool == comma && read["currency"] as? String == currency &&
                      (read["months"] as? [String])?.count == 48, "dates, decimals and money are read as in " + name)
        }
        try check(["ar_EG","he_IL","fa_IR"].allSatisfy { name in
            (WorksheetRegion.settings(region:Locale(identifier:name))["currency"] as? String)?.range(of:"\\p{Cf}",options:.regularExpression) == nil
        }, "a currency sign is read without the marks of right-to-left writing")
        let regional = order == "mdy" ? "2020-05-06" : order == "dmy" ? "2020-06-05" : "5/6/2020"
        // The first key opens the cell also where it is not one of ASCII's: the sign of €5.50 and the É of Émile were lost. Euros are read in every region.
        for (text, value, shown) in [("€5.50","5.5","5.5"),("Émile","Émile","Émile"),("NA","NA","NA"),("2026-03-09","2026-03-09","2026-03-09"),("1,234.5","1234.5","1234.5"),("5/6/2020",regional,regional),
                                     ("6%","0.06","6%"),("(5)","-5","-5"),("25:30","25:30:00","25:30:00")] {
            try await press(text)
            try await column(value + ",20,30,777")
            _ = try await js(reopened,"statsDirectGrid.selectCells({x:0,y:1,width:1,height:1});true")
            try await wait { try await yes(reopened,"document.getElementById('cellValue').value==='\(shown)'") }
            _ = try await js(reopened,"statsDirectGrid.undo();true")
            try await column("10,20,30,777")
            try await wait { try await yes(reopened,"document.getElementById('cellValue').value==='10'") }
        }
        try check(true,"typing over a number stores the value that was typed with its format, as one Undo step")
        // An accent comes before its letter (Option-E, then E). The cell opens with its text selected and the page asks the app for the accent once
        // more, for the open cell; when nothing follows, the cell keeps its value. Only a real keyboard composes the letter: that is tried by hand.
        _ = try await js(reopened,"statsDirectGrid.selectCells({x:0,y:1,width:1,height:1});true")
        try await wait { try await yes(reopened,"document.querySelector('label[for=cellValue]')?.textContent==='A2'") }
        _ = try await js(reopened,"""
            window.accents=0;window.askApp=globalThis.statsDirectAccent;globalThis.statsDirectAccent=()=>{window.accents++;};
            window.pressed=key=>new KeyboardEvent('keydown',{key,altKey:key==='Dead',bubbles:true,cancelable:true});
            (()=>{const canvas=document.querySelector('[data-testid=data-grid-canvas]');canvas.focus();canvas.dispatchEvent(pressed('Dead'));})();true
            """)
        try await wait { try await yes(reopened,"(()=>{const cell=document.querySelector('#portal textarea');return !!cell&&cell===document.activeElement&&cell.value==='10'&&cell.selectionStart===0&&cell.selectionEnd===2})()") }
        try check(try await yes(reopened,"window.accents===1&&window.askApp!==undefined"), "an accent typed over a cell opens it with its text selected and is asked for once")
        _ = try await js(reopened,"document.querySelector('#portal textarea').dispatchEvent(pressed('Enter'));true")
        try await wait { try await yes(reopened,"!document.querySelector('#portal textarea')") }
        try await column("10,20,30,777")
        // An accent without a letter: WebKit names the Return or Escape that ends it by both characters.
        for (ending, first) in [("\\u001b","10"),("\\r","´")] {
            _ = try await js(reopened,"statsDirectGrid.selectCells({x:0,y:1,width:1,height:1});true")
            try await wait { try await yes(reopened,"document.querySelector('label[for=cellValue]')?.textContent==='A2'") }
            _ = try await js(reopened,"(()=>{const canvas=document.querySelector('[data-testid=data-grid-canvas]');canvas.focus();canvas.dispatchEvent(pressed('Dead'));})();true")
            try await wait { try await yes(reopened,"!!document.querySelector('#portal textarea')") }
            _ = try await js(reopened,"""
                (()=>{const cell=document.querySelector('#portal textarea');
                Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype,'value').set.call(cell,'´');cell.dispatchEvent(new Event('input',{bubbles:true}));})();true
                """)
            _ = try await js(reopened,"document.querySelector('#portal textarea').dispatchEvent(pressed('´\(ending)'));true")
            try await wait { try await yes(reopened,"!document.querySelector('#portal textarea')") }
            try await column(first + ",20,30,777")
        }
        _ = try await js(reopened,"statsDirectGrid.undo();true")
        try await column("10,20,30,777")
        try check(true,"an accent without a letter is entered by Return and given up by Escape")
        _ = try await js(reopened,"globalThis.statsDirectAccent=window.askApp;true")
        _ = try await js(reopened,"statsDirectGrid.selectCells({x:0,y:1,width:1,height:1});statsDirectGrid.worksheetCommand('formatCells',{format:{numberFormat:'0%'}});true")
        try await press("4",sign:true)
        try await column("0.04,20,30,777")
        _ = try await js(reopened,"statsDirectGrid.selectCells({x:0,y:1,width:1,height:1});true")
        try await wait { try await yes(reopened,"document.getElementById('cellValue').value==='4%'") }
        _ = try await js(reopened,"statsDirectGrid.undo();statsDirectGrid.undo();true")
        try await column("10,20,30,777")
        try check(true,"a number typed in a percentage cell is that percentage, and its editor shows the sign")
        _ = try await js(reopened,"statsDirectGrid.selectCells({x:0,y:2,width:1,height:1});true")
        try await run("deleteRow")
        try await wait { try await yes(reopened,"statsDirectGrid.columnValues({columns:[0],first:2,last:4}).columns[0].values.join(',')==='10,30,777'") }
        _ = try await js(reopened,"statsDirectGrid.undo();true")
        try await column("10,20,30,777")
        try await run("insertSheet")
        try await wait { reopened.worksheetMenuState["sheetCount"] as? Int == 2 }
        try await answer("deleteSheet",returnPresses:"Cancel")
        try check(reopened.worksheetMenuState["sheetCount"] as? Int == 2, "Return keeps the worksheet")
        try await run("deleteSheet")
        try await wait { viewer.window.attachedSheet?.defaultButtonCell != nil }
        func button(_ title: String, in view: NSView?) -> NSButton? {
            if let found = view as? NSButton, found.title == title { return found }
            for inner in view?.subviews ?? [] { if let found = button(title, in:inner) { return found } }
            return nil
        }
        button("Delete Sheet", in:viewer.window.attachedSheet?.contentView)?.performClick(nil)
        try await wait { reopened.worksheetMenuState["sheetCount"] as? Int == 1 }
        try check(reopened.worksheetMenuState["sheet"] as? String == "Baseline", "Delete Sheet removes only the worksheet in front")
        // Pasted text is read as if it had been typed, but what was text where it was copied stays text, also in another workbook.
        func edit(_ command: String) {
            let item = NSMenuItem(title:command,action:#selector(Viewer.editCommand(_:)),keyEquivalent:"")
            item.representedObject = command
            viewer.editCommand(item)
        }
        func pick(_ doc: Document,_ x: Int,_ y: Int,_ width: Int) async throws {
            _ = try await doc.web.callAsyncJavaScript("statsDirectGrid.selectCells({x,y,width,height:1}); await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve))); return true",
                arguments:["x":x,"y":y,"width":width],in:nil,contentWorld:.page)
        }
        _ = try await js(reopened,"statsDirectGrid.setCellText({col:3,row:1,text:\"'1-2\"});statsDirectGrid.setCellText({col:4,row:1,text:'2020-06-05'});true")
        try await pick(reopened,3,1,2)
        privateBoard.clearContents()
        edit("copy")
        try await wait { privateBoard.string(forType:.string) == "1-2\t2020-06-05" }
        let other = viewer.newDocument(kind:"grid",title:"Another workbook",url:viewer.root.appendingPathComponent("Grid/index.html"))
        defer { if viewer.documents.contains(where:{$0 === other}) { viewer.remove(other) } }
        try await wait { try await yes(other,"!!window.statsDirectGrid") }
        _ = try await other.web.callAsyncJavaScript("await statsDirectGrid.loadWorkbook({name:'Another', sheets:[{name:'Study',rows:20,columns:5,headerRow:false,cells:[{row:17,col:2,kind:'datetime',number:46000+1e-9,text:'2025-12-09 00:00:00'},{row:17,col:3,kind:'datetime',number:46000+4e-9,text:'2025-12-09 00:00:00'}]}]}); return true",arguments:[:],in:nil,contentWorld:.page)
        try await wait { try await yes(other,"!!document.querySelector('.canvas canvas')") }
        func paste(row: Int, _ kinds: String) async throws {
            try await pick(other,0,row - 1,1)
            edit("paste")
            try await wait { try await yes(other,"statsDirectGrid.columnValues({columns:[0,1],first:\(row),last:\(row)}).columns.map(c=>c.kinds[0]).join()==='\(kinds)'") }
        }
        try await paste(row:1,"text,datetime")
        try check(try await yes(other,"!document.querySelector('footer [role=status]').textContent.includes('became')"), "a label that was text in one workbook is pasted as text in another, beside a date")
        privateBoard.clearContents()
        try check(privateBoard.setString("1-2\t10-11",forType:.string), "text of another program prepared")
        try await paste(row:3,"datetime,datetime")
        try await wait { try await yes(other,"document.querySelector('footer [role=status]').textContent.includes('2 short entries became dates or times')") }
        _ = try await js(other,"statsDirectGrid.undo();true")
        try await pick(other,0,2,2)
        _ = try await js(other,"statsDirectGrid.worksheetCommand('formatCells',{format:{numberFormat:'@'}});true")
        try await paste(row:3,"text,text")
        try check(true,"text of another program is read as if it had been typed, the worksheet says so, and cells with the Text format keep it")
        // Excel's text has what it shows. Its own cells are beside it, in the way that Excel puts them on the clipboard.
        guard let file = ProcessInfo.processInfo.environment["STATSDIRECT_EXCEL_COPY"] else { throw NSError(domain:"No synthetic Excel copy",code:1) }
        let excel = try Data(contentsOf:URL(fileURLWithPath:file)), shown = "3.14\t5-Jun\r\n0.333333333\t12.3%\r\n"
        func copyInExcel(_ kinds: [String: Data]) throws {
            privateBoard.clearContents()
            guard privateBoard.setString(shown,forType:.string), kinds.allSatisfy({ privateBoard.setData($1,forType:.init($0)) }) else { throw NSError(domain:"Cannot prepare the Excel copy",code:1) }
        }
        let program = ["com.microsoft.appbundleid":Data("com.microsoft.Excel".utf8)], excelCells = program.merging(["com.microsoft.Embed-Source":excel]) { $1 }
        let unreadable = program.merging(["com.microsoft.Embed-Source":Data("no workbook".utf8)]) { $1 }
        let left = ["public.rtf":Data(#"{\rtf1\mac \ansicpg1252{\fonttbl{\f0\fnil Arial;}}\trowd \trgaph30\trleft-30\trrh260\cellx2470\pard \intbl \ql 3.14\cell \pard \intbl \row}"#.utf8)]
        func pasted(row: Int, _ expected: String) async throws {
            try await wait { try await yes(other,"JSON.stringify(statsDirectGrid.columnValues({columns:[0,1],first:\(row),last:\(row + 1)}).columns.map(c=>c.values))===\(viewer.jsString(expected))") }
        }
        try copyInExcel(excelCells)
        try await pick(other,0,5,1)
        edit("paste")
        try await pasted(row:6,#"[["3.14159","0.3333333333333333"],["2025-06-05","0.12345"]]"#)
        try check(try await yes(other,"document.querySelector('footer [role=status]').textContent.startsWith('Pasted data · Undo')"), "Paste keeps every digit of cells copied in Excel, the year of a date and the number behind a percentage")
        _ = try await js(other,"statsDirectGrid.undo();true")
        try await pasted(row:6,#"[["",""],["",""]]"#)
        try await pick(other,0,8,1)
        try await run("pasteSpecial")
        try await wait { viewer.window.attachedSheet != nil }
        button("OK",in:viewer.window.attachedSheet?.contentView)?.performClick(nil)
        try await pasted(row:9,#"[["3.14159","0.3333333333333333"],["2025-06-05","0.12345"]]"#)
        try check(true,"Undo takes the paste back in one step, and Paste Special brings the same values")
        for (copy,says) in [(unreadable,"The full values could not be read from Excel"),(left,"keep the workbook open in Excel until you have pasted"),(program,"")] {
            try copyInExcel(copy)
            try await pick(other,0,11,1)
            edit("paste")
            try await pasted(row:12,#"[["3.14","0.333333333"],["\#(Calendar.current.component(.year,from:Date()))-06-05","0.123"]]"#)
            let status = (try await js(other,"document.querySelector('footer [role=status]').textContent") as? String) ?? ""
            try check(says.isEmpty ? status.hasPrefix("Pasted data · Undo") : status.hasPrefix("Pasted data. ") && status.contains(says),
                      "the shown text is pasted from Excel, and the worksheet says \(says.isEmpty ? "nothing of text from inside a cell" : "why digits are missing: " + says)")
            _ = try await js(other,"statsDirectGrid.undo();true")
            try await pasted(row:12,#"[["",""],["",""]]"#)
        }
        // The value goes on the private pasteboard. Only a paste of that same copy in this workbook carries the formula.
        _ = try await js(other,"statsDirectGrid.setCellText({col:0,row:13,text:'3'});statsDirectGrid.setCellText({col:0,row:14,text:'7'});true")
        try await pick(other,1,13,1)
        _ = try await js(other,"""
            (()=>{const field=document.querySelector('#cellValue');
            field.focus();
            Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(field,'=A14*2');
            field.dispatchEvent(new InputEvent('input',{bubbles:true,data:'=A14*2'}));
            field.blur();document.querySelector('.canvas canvas').focus();})();true
            """)
        try await pasted(row:14,#"[["3","7"],["6",""]]"#)
        privateBoard.clearContents()
        edit("copy")
        try await wait { privateBoard.string(forType:.string) == "6" }
        try await pick(other,1,14,1)
        edit("paste")
        try await pasted(row:14,#"[["3","7"],["6","14"]]"#)
        try await wait { try await yes(other,"document.querySelector('#cellValue').value==='=A15*2'") }
        _ = try await js(other,"statsDirectGrid.setCellText({col:0,row:14,text:'8'});true")
        try await pasted(row:14,#"[["3","8"],["6","16"]]"#)
        edit("undo")
        try await pasted(row:14,#"[["3","7"],["6","14"]]"#)
        try check(true,"Copy adjusts A14 to A15 and the pasted formula follows an edit and its Undo")
        privateBoard.clearContents()
        try check(privateBoard.setString("=A15*2",forType:.string), "the same expression supplied as external text")
        try await pick(other,1,15,1)
        edit("paste")
        try await wait { try await yes(other,"(()=>{const b=statsDirectGrid.columnValues({columns:[1],first:16,last:16}).columns[0];return b.kinds[0]==='text' && b.values[0]==='=A15*2'})()") }
        try check(true,"Paste leaves a formula from plain text unevaluated")
        // Equal clipboard text, two different times in the same workbook.
        try await pick(other,2,17,2)
        privateBoard.clearContents()
        edit("copy")
        try await wait { privateBoard.string(forType:.string)?.contains("2025-12-09") == true }
        try await pick(other,2,18,1)
        edit("paste")
        try await wait { try await yes(other,"(()=>{const c=statsDirectGrid.columnValues({columns:[2,3],first:19,last:19}).columns;return c[0].serials?.[0]===46000+1e-9 && c[1].serials?.[0]===46000+4e-9})()") }
        try check(true,"Copy preserves two submillisecond readings even with the same date label")
        // The table of a form, with the keyboard and with its button.
        viewer.openAnalysisOperation("UnivariateSummary",label:"Summary",sourceID:nil)
        guard let form = viewer.active, form.kind == "operation" else { throw NSError(domain:"No analysis form",code:1) }
        defer { if viewer.documents.contains(where:{$0 === form}) { viewer.remove(form) } }
        func entry(_ expected: String) async throws { try await wait { try await yes(form,"document.querySelector('.cell-editor input')?.value===\(viewer.jsString(expected))") } }
        func choose(_ title: String) async throws {
            let name = viewer.jsString(title)
            try await wait { try await yes(form,"[...document.querySelectorAll('button')].some(b=>b.textContent===\(name) && !b.disabled)") }
            _ = try await js(form,"[...document.querySelectorAll('button')].find(b=>b.textContent===\(name)).click();true")
        }
        try await choose("Enter / paste data")
        try await wait { try await yes(form,"!!document.querySelector('.grid canvas')") }
        try copyInExcel(excelCells)
        _ = try await js(form,"document.querySelector('.grid canvas').focus();true")
        edit("paste")
        try await entry("3.14159")
        try copyInExcel(left)
        _ = try await js(form,"document.querySelector('.grid canvas').focus();true")
        edit("paste")
        try await entry("3.14")
        try await wait { try await yes(form,"document.querySelector('.data-input').textContent.includes('keep the workbook open in Excel until you have pasted')") }
        try copyInExcel(excelCells)
        try await choose("Paste data")
        try await entry("3.14159")
        try check(try await yes(form,"!document.querySelector('.data-input').textContent.includes('full values')"), "the table of an analysis form takes the full values from the keyboard and from its button")
    }
}
