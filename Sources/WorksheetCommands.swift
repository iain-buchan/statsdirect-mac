import Cocoa
import WebKit

// The same command and validation path serves the menu bar, the grid context
// menu and VoiceOver. Only the context menu carries an existing selection token.
extension Viewer {
    func addSheetCommands(to menu: NSMenu, document: Document? = nil, token: String? = nil) {
        func item(_ title: String, _ action: String, in target: NSMenu) {
            let entry = NSMenuItem(title: title, action: #selector(runSheetCommand(_:)), keyEquivalent: "")
            entry.target = self
            var context = ["command": action]
            if let token, let document {
                context["token"] = token
                context["document"] = document.id
                entry.isEnabled = sheetCommandEnabled(action, document)
                entry.state = sheetCommandState(action, document)
            }
            entry.representedObject = context
            target.addItem(entry)
        }
        func group(_ title: String, _ actions: [(String,String)]) {
            let entry = NSMenuItem(title: title, action: nil, keyEquivalent: "")
            let child = NSMenu(title: title)
            child.autoenablesItems = token == nil
            for (name,action) in actions { item(name, action, in: child) }
            entry.submenu = child
            menu.addItem(entry)
        }
        func choice(_ title: String, _ command: String) { item(title, command, in: menu) }
        group("Insert", [("Row","insertRow"), ("Column","insertColumn"), ("Cells…","insertCells"), ("Sheet","insertSheet")])
        group("Delete", [("Delete Row","deleteRow"), ("Delete Column","deleteColumn"), ("Delete Special…","deleteSpecial"), ("Delete Sheet…","deleteSheet")])
        group("Fill", [("Fill Down","fillDown"), ("Fill Right","fillRight")])
        if token == nil { choice("Clear Selection", "clearSelection") }
        choice("Paste Special…", "pasteSpecial")
        menu.addItem(.separator())
        group("Row", [("Hide","hideRows"), ("Unhide","unhideRows")])
        group("Column", [("Hide","hideColumns"), ("Unhide","unhideColumns"), ("Auto-fit Width","autoFitWidth")])
        choice("Freeze Panes", "freezePanes")
        choice("AutoFilter", "autoFilter")
        choice("Sort…", "sort")
        if token == nil { choice("Sort a Copy…", "sortCopy") }
        choice("Go To Cell…", "goToCell")
        choice("Replace…", "replace")
        menu.addItem(.separator())
        choice("Format Cells…", "formatCells")
        choice("Default Font…", "defaultFont")
        group("Comment", [("Insert Comment…","insertComment"), ("Edit Comment…","editComment"),
                          ("Show Comment","showComment"), ("Hide Comment","hideComment"), ("Delete Comment","deleteComment")])
        choice("Rename Sheet…", "renameSheet")
        choice("Lock Sheet", "lockSheet")
        choice("Sheet Settings…", "sheetSettings")
        menu.addItem(.separator())
        choice(token == nil ? "Describe Column Data" : "Summary…", "describe")
        choice("Export to R (clipboard)", "copyR")
        choice("Page Setup…", "pageSetup")
        choice("Print Preview", "printPreview")
    }

    func sheetCommandState(_ action: String, _ doc: Document) -> NSControl.StateValue {
        let key = ["lockSheet":"locked", "freezePanes":"frozen", "autoFilter":"filtered"][action]
        guard let key, doc.kind == "grid", doc.worksheetMenuState[key] as? Bool == true else { return .off }
        return .on
    }

    func sheetCommandEnabled(_ action: String, _ doc: Document) -> Bool {
        guard active === doc, doc.kind == "grid", !doc.gridUnavailable, !doc.fileBusy,
              !doc.web.isLoading, window.attachedSheet == nil, NSApp.modalWindow == nil,
              activeGraphEditor == nil else { return false }
        let state = doc.worksheetMenuState
        func flag(_ key: String) -> Bool { state[key] as? Bool == true }
        // A modal in WebKit does not count as an attached AppKit sheet.
        guard !flag("dialogOpen") else { return false }
        let selected = flag("hasSelection"), one = flag("editable") && selected
        let cell = state["cell"] != nil
        switch action {
        case "goToCell", "printPreview": return true
        case "describe": return selected
        case "copyR": return flag("multiCell")
        case "sortCopy": return selected
        case "lockSheet": return !flag("lockProtected")
        default: break
        }
        guard !flag("locked") else { return false }
        switch action {
        case "insertSheet", "renameSheet", "deleteSheet":
            let multiple = (state["visibleSheetCount"] as? Int ?? 0) > 1
            return !flag("structureProtected") && !flag("filtered") && (action != "deleteSheet" || multiple)
        case "insertRow", "deleteRow", "insertColumn", "deleteColumn", "insertCells", "deleteSpecial":
            return one && !flag("filtered")
        case "fillDown", "fillRight": return one
        case "clearSelection", "formatCells", "autoFitWidth": return selected
        case "pasteSpecial": return one && worksheetPasteboard.availableType(from: [.string]) != nil
        case "sort": return flag("multiCell")
        case "replace", "defaultFont", "sheetSettings", "pageSetup": return true
        case "unhideRows": return !flag("filterRowsBlocked") && !flag("filtered") && flag("hiddenRows")
        case "unhideColumns": return !flag("filtered") && flag("hiddenColumns")
        case "hideRows": return !flag("filterRowsBlocked") && !flag("filtered") && selected && !flag("hasColumns")
        case "hideColumns": return !flag("filtered") && selected && !flag("hasRows")
        case "freezePanes": return flag("frozen") || cell
        case "autoFilter": return !flag("filterBlocked") && (flag("filtered") || one)
        case "insertComment": return cell && !flag("hasComment")
        case "deleteComment", "editComment": return flag("hasComment")
        case "showComment": return flag("hasComment") && !flag("commentVisible")
        case "hideComment": return flag("hasComment") && flag("commentVisible")
        default: return false
        }
    }

    @objc func runSheetCommand(_ item: NSMenuItem) {
        guard let doc = active, let request = item.representedObject as? [String:String],
              let action = request["command"], sheetCommandEnabled(action, doc),
              request["document"] == nil || request["document"] == doc.id else { return }
        let token = request["token"]
        switch action {
        case "insertColumn", "deleteColumn", "insertRow", "deleteRow", "insertSheet":
            applySheetStructure(doc, action, token:token)
        case "fillDown", "fillRight", "clearSelection", "insertCells", "deleteSpecial", "goToCell", "renameSheet", "deleteSheet", "pasteSpecial":
            callSheetCommand(doc, "inspect", token:token) { info in self.askWorksheet(doc, action, info) }
        case "describe":
            callSheetCommand(doc, "describe", token:token) { _ in
                self.openAnalysisOperation("QuickSummary", label:"Quick Summary", sourceID:doc.id)
            }
        case "copyR":
            callSheetCommand(doc, "copyR", token:token) { self.copyWorksheetR(doc, $0) }
        case "sortCopy": openAnalysisOperation("SortInPlace", label:"Sort a Copy", sourceID:doc.id)
        case "pageSetup", "printPreview":
            callSheetCommand(doc, "inspect", token:token) { _ in
                if action == "pageSetup" { self.worksheetPageSetup(doc) }
                else { self.worksheetPrintPreview(doc) }
            }
        default: callSheetCommand(doc, action, token:token)
        }
    }

    // The editor's token binds this command to the same sheet, selection and
    // revision across both a modal choice and the background package check.
    func applySheetStructure(_ doc: Document, _ action: String, options: [String:Any] = [:], token: String? = nil) {
        callSheetCommand(doc, "prepareShift", options:["command":action, "options":options], token:token) { plan in
            guard let ticket = plan["token"] as? String else { return }
            guard let id = doc.workbookID else {
                self.callSheetCommand(doc, action, token:ticket)
                return
            }
            self.status.stringValue = "Checking worksheet references…"
            let request: [String:Any] = ["action":"validateInserts", "id":id, "inserts":plan["inserts"] ?? [],
                                         "worksheetEdits":plan["worksheetEdits"] ?? []]
            self.workbookRequest(request) { result in
                self.status.stringValue = ""
                guard self.active === doc, doc.workbookID == id, !doc.fileBusy else { return }
                switch result {
                case .success(let reply): self.callSheetCommand(doc, action, options:["filled":reply["filled"] ?? []], token:ticket)
                case .failure(let error): self.showError(error.localizedDescription, worksheetReadFor:doc)
                }
            }
        }
    }

    private func askWorksheet(_ doc: Document, _ action: String, _ info: [String:Any]) {
        guard let token = info["token"] as? String, window.attachedSheet == nil else { return }
        let alert = NSAlert()
        let field = NSTextField(frame:NSRect(x:0, y:0, width:310, height:25))
        let popup = NSPopUpButton(frame:field.frame, pullsDown:false)
        var choices: [(String,String)] = []
        var accept = "OK"
        // Return carries out a command, as in Excel. Only one that changes hidden cells, or cannot be undone, waits for its button.
        var careful = false
        let clipboardVersion = worksheetPasteboard.changeCount
        switch action {
        case "fillDown", "fillRight", "clearSelection":
            guard info["physicalGaps"] as? Bool == true else { callSheetCommand(doc, action, token:token); return }
            accept = action == "fillDown" ? "Fill Down" : action == "fillRight" ? "Fill Right" : "Clear Selection"
            alert.messageText = accept + " including hidden cells?"
            alert.informativeText = "The selected block contains hidden cells. They will be edited too."
            careful = true
        case "deleteSheet":
            alert.messageText = "Delete sheet"
            alert.informativeText = "This will delete the current sheet. You cannot undo this operation. Are you sure you want to delete this sheet?\n\nThis also clears worksheet undo history."
            careful = true
            accept = "Delete Sheet"
        case "renameSheet":
            alert.messageText = "Rename Sheet"
            field.stringValue = info["sheet"] as? String ?? ""
            alert.accessoryView = field
        case "goToCell":
            alert.messageText = "Go To Cell"
            field.placeholderString = "B12"
            alert.accessoryView = field
        case "insertCells":
            alert.messageText = "Insert Cells"
            choices = [("Shift cells right","right"), ("Shift cells down","down"), ("Entire row","row"), ("Entire column","column")]
        case "deleteSpecial":
            alert.messageText = "Delete Special"
            choices = [("Shift cells left","left"), ("Shift cells up","up"), ("Entire row","row"), ("Entire column","column")]
        case "pasteSpecial":
            alert.messageText = "Paste Special"
            choices = [("All","all"), ("Formulas","formulas"), ("Values","values"), ("Formats","formats")]
            alert.informativeText = "After Copy in this workbook, All and Formulas adjust relative references. All also copies formats and comments. Choose Values for results alone. A copy from Excel brings values and any available number formats."
            if info["hiddenRows"] as? Bool == true || info["hiddenColumns"] as? Bool == true {
                alert.informativeText += " Pasting across hidden rows or columns will also change the hidden cells."
                careful = true
            }
        default: return
        }
        if !choices.isEmpty {
            popup.addItems(withTitles:choices.map { $0.0 })
            alert.accessoryView = popup
        }
        if let view = alert.accessoryView {
            view.setAccessibilityLabel(alert.messageText)
            alert.window.initialFirstResponder = view
        }
        let confirm = alert.addButton(withTitle:accept)
        let cancel = alert.addButton(withTitle:"Cancel")
        cancel.keyEquivalent = "\u{1b}"
        alert.alertStyle = careful ? .warning : .informational
        if careful { confirm.keyEquivalent = ""; alert.window.defaultButtonCell = cancel.cell as? NSButtonCell }
        alert.beginSheetModal(for:window) { response in
            guard response == .alertFirstButtonReturn, self.active === doc, !doc.fileBusy else { return }
            let index = popup.indexOfSelectedItem
            if !choices.isEmpty && !choices.indices.contains(index) { return }
            switch action {
            case "fillDown", "fillRight", "clearSelection":
                self.callSheetCommand(doc, action, options:["confirmed":true], token:token)
            case "deleteSheet": self.applySheetStructure(doc, action, options:["confirmed":true], token:token)
            case "goToCell": self.callSheetCommand(doc, action, options:["address":field.stringValue], token:token)
            case "renameSheet": self.applySheetStructure(doc, action, options:["name":field.stringValue], token:token)
            case "pasteSpecial":
                guard self.worksheetPasteboard.changeCount == clipboardVersion,
                      let text = self.worksheetPasteboard.string(forType:.string) else {
                    self.gridStatus(doc, "The clipboard changed. Copy the cells again.")
                    return
                }
                var options: [String: Any] = ["mode":choices[index].1,"text":text,"changeCount":clipboardVersion,"confirmed":true]
                options["textCells"] = self.textCellsOnClipboard ?? self.excelCellsOnClipboard().flatMap { try? JSONSerialization.jsonObject(with: Data($0.utf8)) as? [String: Any] }
                self.callSheetCommand(doc, action, options:options, token:token)
            default: self.applySheetStructure(doc, action, options:["direction":choices[index].1], token:token)
            }
        }
    }

    private func copyWorksheetR(_ doc: Document, _ result: [String:Any]) {
        guard let data = result["data"] as? [String:Any] else { return }
        do {
            let script = try WorksheetRScript.build(data) + "copied.data <- worksheet_data\n"
            guard script.utf8.count <= WorksheetRScript.maximumBytes else {
                gridStatus(doc, WorksheetRScript.sizeMessage)
                return
            }
            worksheetPasteboard.clearContents()
            let copied = worksheetPasteboard.setString(script, forType:.string)
            gridStatus(doc, copied ? "Selection copied as R code for copied.data" : "The R code could not be copied.")
        } catch { showError(error.localizedDescription, worksheetReadFor:doc) }
    }

    func callSheetCommand(_ doc: Document, _ command: String, options: [String:Any] = [:],
                          token: String? = nil, then: (([String:Any]) -> Void)? = nil) {
        guard active === doc, !doc.gridUnavailable, !doc.fileBusy else { return }
        let arguments: [String: Any] = ["command":command, "options":options, "token":token ?? ""]
        doc.web.callAsyncJavaScript("return window.statsDirectGrid.worksheetCommand(command, options, token || undefined)",
                                    arguments:arguments, in:nil, in:.page) { outcome in
            guard self.active === doc, !doc.gridUnavailable else { return }
            switch outcome {
            case .failure(let error): self.gridStatus(doc, self.javaScriptMessage(error))
            case .success(let result):
                guard let info = result as? [String:Any], info["ok"] as? Bool == true else {
                    self.status.stringValue = (result as? [String:Any])?["message"] as? String ?? "The worksheet command could not be completed."
                    return
                }
                // The worksheet says itself what was done. An earlier error in the window's status line no longer applies.
                if !["inspect","prepareShift"].contains(command) { self.status.stringValue = "" }
                then?(info)
            }
        }
    }
}
