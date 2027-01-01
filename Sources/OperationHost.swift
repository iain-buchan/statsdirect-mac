import Cocoa
import WebKit

struct WorksheetCommand: Encodable {
    let id: String
    let label: String
    let title: String
    let path: [String]
    var disabled = false
    var helpKeywords: [String]?
    /// A guided analysis, which opens in a tab of its own and has its variables chosen there (Windows WorksheetCommand.IsGuide).
    @MainActor var isGuide: Bool { id == PropensityGuide.command }
}

extension Viewer {
    func populateOperationMenu(_ menu: NSMenu) {
        do {
            let catalog = try JSONSerialization.jsonObject(with: Data(contentsOf: root.appendingPathComponent("analysis-menu.json"))) as! [String: Any]
            analysisCatalog = catalog["operations"] as? [String: [String: Any]] ?? [:]
            func append(_ nodes: [[String: Any]], to parent: NSMenu, path: [String]) {
                for node in nodes {
                    if node["separator"] as? Bool == true { parent.addItem(.separator()); continue }
                    let title = node["label"] as? String ?? "Analysis"
                    let item = NSMenuItem(title: title, action: nil, keyEquivalent: "")
                    if let children = node["children"] as? [[String: Any]] {
                        let child = NSMenu(title: title); item.submenu = child
                        append(children, to: child, path: path + [title])
                    } else if node["command"] as? String == "calculator" {
                        // The Windows menu's own command item: the Mac's calculator pane, in the place Windows gives it (its own section before Options).
                        item.target = self; item.action = #selector(showCalculator)
                        worksheetCommands.append(WorksheetCommand(id: "calculator", label: title, title: title, path: path))
                    } else if node["command"] as? String == "graphical-models" {
                        // The Windows menu's own command item (5.4.14), in the place Windows gives it. A local editor with no data
                        // requirement: deliberately outside the worksheet commands and the AI catalogues.
                        item.target = self; item.action = #selector(showGraphicalModels)
                        item.toolTip = node["tooltip"] as? String
                    } else if node["command"] as? String == PropensityGuide.command {
                        // The Windows menu's own command item (5.4.18): a guided analysis in a tab of its own. Analyse and the
                        // assistants know it by name, as a guide that chooses no variable and runs nothing.
                        item.target = self; item.action = #selector(showPropensityScores)
                        item.toolTip = node["tooltip"] as? String
                        let keywords = helpPane.keywords(forTopic: String(PropensityGuide.helpPath.dropFirst(5)))
                        worksheetCommands.append(WorksheetCommand(id: PropensityGuide.command, label: title, title: title, path: path,
                                                                 helpKeywords: keywords.isEmpty ? nil : keywords))
                    } else if let operation = node["operation"] as? String {
                        item.toolTip = analysisCatalog[operation]?["unavailable"] as? String
                        item.target = self; item.action = #selector(openAnalysisOperation(_:)); item.representedObject = operation
                        if operation == "TPaired" { item.keyEquivalent = "t" }
                        if operation == "ExactChiRbyCScreen" { item.keyEquivalent = "4" }
                        let definition = analysisCatalog[operation]
                        let help = definition?["help"] as? String
                        let keywords = help.flatMap { path in
                            path.hasPrefix("Help/") ? helpPane.keywords(forTopic:String(path.dropFirst(5))) : nil
                        } ?? []
                        worksheetCommands.append(WorksheetCommand(id: operation, label: title, title: definition?["title"] as? String ?? title,
                                                                 path: path, disabled: definition == nil || definition?["unavailable"] != nil,
                                                                 helpKeywords: keywords.isEmpty ? nil : keywords))
                    }
                    parent.addItem(item)
                }
            }
            let tree = (catalog["menus"] as? [[String: Any]])?.first { $0["label"] as? String == menu.title }
            append(tree?["children"] as? [[String: Any]] ?? [], to: menu, path: [menu.title])
        } catch { showError("The \(menu.title) menu could not be loaded: " + error.localizedDescription) }
    }
    @objc func openAnalysisOperation(_ sender: NSMenuItem) {
        guard let operation = sender.representedObject as? String else { return }
        if operation == "SortInPlace", let source = active, source.kind == "grid" {
            callSheetCommand(source, "sort")
            return
        }
        openAnalysisOperation(operation, label: sender.title, sourceID: analysisSourceID)
    }
    func openWorksheetCommand(_ id: String, source: Document) {
        guard active === source, window.attachedSheet == nil,
              let command = worksheetCommands.first(where: { $0.id == id && !$0.disabled }) else { return }
        if command.id == "calculator" { showCalculator(); return }
        if command.isGuide { showPropensityScores(); return }
        if command.id == "SortInPlace" { callSheetCommand(source, "sort"); return }
        openAnalysisOperation(command.id, label: command.label, sourceID: source.id)
    }
    func openAnalysisOperation(_ operation: String, label: String, sourceID: String?,
                               initialSource: [String: Any]? = nil, reportDestination: WorksheetAIReportDestination? = nil) {
        guard let definition = analysisCatalog[operation] else { return }
        let doc: Document
        if operation == "ExactChiRbyCScreen" {
            doc = showChiSquare(sourceID: sourceID)
        } else {
            let title = nextAnalysisTitle(definition["title"] as? String ?? label)
            doc = newDocument(kind: "operation", title: title, url: root.appendingPathComponent("Grid/operation.html"))
            doc.operationName = operation
        }
        doc.operationSourceID = sourceID
        doc.initialOperationSource = initialSource
        doc.operationReportDestination = reportDestination
    }
    func handleOperation(_ message: WKScriptMessage) {
        guard message.name == "statsDirectOperation", message.frameInfo.isMainFrame,
              let web = message.webView, let doc = document(for: web), doc.kind == "operation",
              web.url?.standardizedFileURL == root.appendingPathComponent("Grid/operation.html").standardizedFileURL,
              let body = message.body as? [String: Any], let action = body["action"] as? String else { return }
        switch action {
        case "repeatAccent": (web as? ReportWebView)?.repeatAccent()
        case "ready":
            var config = doc.operationName.flatMap { analysisCatalog[$0] } ?? doc.followOnDefinition ?? [:]; config["title"] = doc.title
            config["derivedOutput"] = supportsDerivedWorksheet(doc.operationName ?? "")
            if let destination = doc.operationReportDestination { config["reportDestination"] = destination.title }
            if doc.managedScript != nil { config = ["title": doc.title, "id": "UserScript"] }
            doc.operationReady = true
            operationScript(doc, "configure", config)
            refreshOperationSource(doc) { self.startOperation(doc) }
        case "repeat": doc.repeatAnalysis = body["enabled"] as? Bool == true
        case "outputMode":
            if let include = body["includeSource"] as? Bool { doc.includeSourceColumns = include }
            if let placement = body["placement"] as? String { doc.outputPlacement = placement }
        case "refresh": refreshOperationSource(doc)
        case "pickWorksheetRanges": beginWorksheetRangePick(doc, body)
        case "reviewWorksheetPick": endWorksheetSequence(doc)
        case "selectionHelp": openHelp(root.appendingPathComponent("Help/workbook/selecting_data.htm"), title: "Selecting data")
        case "columns": fetchOperationColumns(doc, body)
        case "keepResult": keepResult(doc, id: body["id"] as? String)
        case "help":
            if let path = methodHelpPath(doc) { openHelp(root.appendingPathComponent(path), title: doc.title) } else { helpLibrary() }
        case "followOn": openFollowOn(from: doc, body)
        case "groupsByIdentifier":
            // As on Windows, the layout chosen during a prompt becomes the default for later analyses.
            var defaults = SavedOptions.read(SavedOptions.analysis)
            defaults["selectGroupsByIdentifier"] = body["value"] as? Bool ?? false
            UserDefaults.standard.set(defaults, forKey: SavedOptions.analysis)
        case "paste":
            if let clipboard = worksheetClipboardArguments() { web.evaluateJavaScript("window.statsDirectOperation?.pasteText?.(\(clipboard))") }
        case "start":
            startOperation(doc)
        case "answer":
            guard let id = doc.analysisJobID, let token = body["token"], var value = body["value"] else { return }
            if var input=value as? [String:Any], input["columns"] != nil {
                if input["worksheetRevision"] != nil { takeWorksheetRevision(&input, doc); value = input }
                let slices = input["slices"] is [[String: Any]]
                // Separate areas: where the results go keeps the geometry of the submitted read, whatever is selected later. As on
                // Windows, whose current selection is that of the last question, the last data given decide the place.
                let target = input.removeValue(forKey: "worksheetWriteTarget") as? [String: Any]
                if slices, let target, target["sheet"] is Int, target["sheetName"] is String,
                   let sourceID = doc.operationSnapshotSourceID {
                    doc.operationSliceOutput = (sourceID, target)
                    // A set of separate areas carries its read version on the write target.
                    if doc.firstWorksheetRead == nil,
                       var revision = target["revision"] as? [String:Any] {
                        revision["sheetIndex"] = target["sheet"]
                        revision["sheetName"] = target["sheetName"]
                        revision["document"] = sourceID
                        doc.firstWorksheetRead = revision
                    }
                } else {
                    doc.operationSliceOutput = nil
                    // Grouped ranges have no single write target. The grid
                    // checked every part against the same workbook revision.
                    if doc.firstWorksheetRead == nil,
                       let first = (input["slices"] as? [[String:Any]])?.first,
                       var read = first["revision"] as? [String:Any],
                       let sourceID = doc.operationSnapshotSourceID {
                        read["sheetIndex"] = first["sheetIndex"]
                        read["sheetName"] = first["sheetName"]
                        read["document"] = sourceID
                        doc.firstWorksheetRead = read
                    }
                }
                value = input
                doc.operationInputRange = input["range"] as? [String: Any]
                doc.operationInputEntered = input["range"] == nil && !slices
                // The workbook a worksheet frame came from, as the Document names it (the grid's own name differs for a new
                // worksheet), and its path when saved: the engine attaches them to the frame's variables, so the record of the
                // run points at the file as a Windows run's does (HostParameters.AttachOrigins).
                if var worksheet = input["worksheet"] as? [String: Any],
                   let source = documents.first(where: { $0.id == (doc.operationSnapshotSourceID ?? doc.operationSourceID ?? analysisSourceID) }), source.kind == "grid" {
                    worksheet["workbook"] = source.workbookName
                    if let path = source.workbookSourceURL?.path { worksheet["workbookPath"] = path } else { worksheet["workbookPath"] = nil }
                    input["worksheet"] = worksheet; value = input
                }
            }
            if var answer = value as? [String: Any], var fields = answer["values"] as? [String: Any] {
                for (name, candidate) in fields {
                    if var input = candidate as? [String: Any], input["worksheetRevision"] != nil {
                        takeWorksheetRevision(&input, doc); fields[name] = input
                    }
                    guard var input = fields[name] as? [String: Any], input["slices"] is [[String: Any]] else { continue }
                    input["worksheetWriteTarget"] = nil; fields[name] = input
                    guard var worksheet = input["worksheet"] as? [String: Any],
                          let source = documents.first(where: { $0.id == doc.operationSnapshotSourceID }), source.kind == "grid" else { continue }
                    worksheet["workbook"] = source.workbookName
                    worksheet["workbookPath"] = source.workbookSourceURL?.path
                    input["worksheet"] = worksheet
                    fields[name] = input
                }
                answer["values"] = fields
                value = answer
            }
            operationRequest(["action": "answer", "id": id, "token": token, "value": value], doc: doc, id: id)
        case "cancel": cancelOperation(doc)
        default: break
        }
    }
    /// The form's Cancel. Reliability audit C3: a cancel that comes before the engine has registered the job waits for Start's
    /// answer, as Close does; the job is then cancelled and released.
    func cancelOperation(_ doc: Document) {
        guard let id = doc.analysisJobID else { return }
        doc.analysisCancelled = true
        guard !doc.operationStarting else { return }
        operationRequest(["action": "cancel", "id": id], doc: doc, id: id)
    }
    func startOperation(_ doc: Document) {
        dismissWorksheetRangePicker(for: doc)
        doc.advancingWorksheetID = nil
        doc.worksheetPickerPaused = false
        doc.firstWorksheetRead = nil
        guard let operation = doc.operationName, analysisCatalog[operation]?["unavailable"] == nil else { return }
        guard doc.analysisJobID == nil else { return }
        // A completed run stays open in the engine for follow-ons; a rerun replaces it.
        if let previous = doc.completedJobID { doc.completedJobID = nil; analysisRequest(["action": "release", "id": previous], entry: "statsdirect_operation") { _ in } }
        doc.operationInputRange = nil; doc.operationInputEntered = false; doc.operationHasSliceInput = false
        doc.operationSliceOutput = nil; doc.operationInputRevision = nil
        let id = UUID().uuidString; doc.analysisJobID = id; doc.analysisCancelled = false; doc.operationStarting = true
        operationScript(doc, "update", ["state": "running", "progress": "Opening input form…"])
        var request: [String: Any] = ["action": "start", "id": id, "operation": operation, "interactiveForms": true]
        if let code = doc.managedScript, let language = doc.managedLanguage { request["script"] = code; request["language"] = language }
        // A follow-on runs on the parent form's current result, which the parent may have replaced since.
        if let parentDocument = doc.parentDocumentID {
            if let parent = documents.first(where: { $0.id == parentDocument }), let parentJob = parent.completedJobID {
                doc.parentJobID = parentJob; request["parent"] = parentJob
                // Follow-on output belongs to the data used for this fit, not to
                // whichever sheet or selection happens to be active now. Entered
                // data must continue to produce a new worksheet by default.
                doc.operationInputRange = parent.operationInputRange
                doc.operationInputRevision = parent.operationInputRevision
                doc.operationHasSliceInput = parent.operationHasSliceInput
                doc.operationSliceOutput = parent.operationSliceOutput
                doc.operationInputEntered = parent.operationInputEntered
                doc.operationSourceSnapshot = parent.operationSourceSnapshot
                doc.operationSnapshotSourceID = parent.operationSnapshotSourceID
                doc.operationSourceID = parent.operationSourceID ?? parent.operationSnapshotSourceID
                operationScript(doc, "setSource", parent.operationSourceSnapshot as Any? ?? NSNull())
            }
            else if analysisCatalog[operation] != nil { doc.parentJobID = nil }
            else {
                doc.analysisJobID = nil; doc.operationStarting = false
                operationScript(doc, "update", ["state": "failed", "error": "The analysis this follows on from is no longer open. Run it again, then choose this method from its result.", "history": []])
                return
            }
        }
        let options = SavedOptions.forRun
        if !options.isEmpty { request["preferences"] = options }
        operationRequest(request, doc: doc, id: id)
    }
    func methodHelpPath(_ doc: Document) -> String? {
        if let operation = doc.operationName, let path = methodHelp(ofOperation: operation) { return path }
        return doc.followOnDefinition?["help"] as? String
    }
    func bundledMethodHelpFile(_ path: String) -> URL? {
        let resources = root.resolvingSymlinksInPath().standardizedFileURL
        let help = resources.appendingPathComponent("Help", isDirectory: true)
        let file = resources.appendingPathComponent(path).resolvingSymlinksInPath().standardizedFileURL
        guard file.path.hasPrefix(help.path + "/") else { return nil }
        return file
    }
    // Help topics are numbered as in the Windows help file; the bundled help's alias table maps them to pages.
    static var helpAliases: [String: String] = [:]
    private var helpTopics: [String: String] {
        if Viewer.helpAliases.isEmpty, let text = try? String(contentsOf: root.appendingPathComponent("Help/Data/Alias.xml"), encoding: .utf8) {
            let pattern = try! NSRegularExpression(pattern: #"Link="([^"]+)"\s+ResolvedId="(\d+)""#)
            for match in pattern.matches(in: text, range: NSRange(text.startIndex..., in: text)) {
                if let link = Range(match.range(at: 1), in: text), let topic = Range(match.range(at: 2), in: text) { Viewer.helpAliases[String(text[topic])] = "Help/" + text[link] }
            }
        }
        return Viewer.helpAliases
    }
    func helpPath(forTopic id: String) -> String? { helpTopics[id] }
    /// The number of its help topic that a section of a report or notebook is saved with (`helpContextId`), by which alone Windows opens
    /// the help of a section; 0 is none, as for text.
    func savedHelpTopic(_ entry: ReportEntry) -> Int {
        guard let path = entry.helpPath ?? methodHelp(ofOperation: entry.operation) else { return 0 }
        let numbers = helpTopics.compactMap { $0.value == path ? Int($0.key) : nil }
        return numbers.min() ?? 0
    }
    // A suggested operation runs on the parent analysis' inputs and results, as on Windows.
    func openFollowOn(from parent: Document, _ body: [String: Any]) {
        guard let operation = body["operation"] as? String else { return }
        guard let parentJob = parent.completedJobID else { operationError(parent, "Run the analysis first, then choose a follow-on from its result."); return }
        let title = body["title"] as? String ?? operation
        var definition: [String: Any] = analysisCatalog[operation] ?? ["id": operation, "title": title, "instant": false]
        if definition["help"] == nil, let topic = body["help"] as? String, let path = helpPath(forTopic: topic) { definition["help"] = path }
        // A follow-on without a help topic of its own keeps the parent's help page, as Windows does.
        if definition["help"] == nil, let inherited = methodHelpPath(parent) { definition["help"] = inherited }
        let doc = newDocument(kind: "operation", title: nextAnalysisTitle(definition["title"] as? String ?? title), url: root.appendingPathComponent("Grid/operation.html"))
        doc.operationName = operation; doc.operationSourceID = parent.operationSourceID
        doc.parentJobID = parentJob; doc.parentDocumentID = parent.id; doc.followOnDefinition = definition
    }
    func operationScript(_ doc: Document, _ method: String, _ object: Any) {
        guard let data = try? JSONSerialization.checkedData(withJSONObject: object, options: [.fragmentsAllowed]) else { return }
        let bridge = doc.kind == "analysis" ? "statsDirectChiSquare" : "statsDirectOperation"
        doc.web.evaluateJavaScript("window.\(bridge)?.\(method)(\(String(decoding: data, as: UTF8.self)))")
    }
    func operationError(_ doc: Document, _ text: String) { operationScript(doc, "error", text) }
    // A message thrown in a page as the page wrote it (WebKit gives an Error as "Error: <message>").
    func pageMessage(_ error: Error) -> String {
        var message = javaScriptMessage(error)
        if (error as NSError).domain == WKError.errorDomain && message.hasPrefix("Error: ") { message.removeFirst(7) }
        return message
    }
    // Takes the worksheet revision a column read carries out of an answer (the engine does not use it) and keeps the run's
    // first, which write-back and the copy of the original columns check.
    func takeWorksheetRevision(_ input: inout [String: Any], _ doc: Document) {
        guard let revision = input.removeValue(forKey: "worksheetRevision") as? [String: Any] else { return }
        if doc.operationInputRevision == nil { doc.operationInputRevision = revision }
        if doc.firstWorksheetRead == nil { doc.firstWorksheetRead = revision }
    }
    static let stoppedWorksheetMessage = "The source worksheet stopped. Reopen the workbook and start the analysis again to use its cells."
    func invalidateOperationSource(_ doc: Document, _ reason: String) {
        endWorksheetSequence(doc)
        doc.operationSourceSnapshot = nil
        operationScript(doc, "setSource", ["unavailableReason": reason])
    }
    func refreshOperationSource(_ doc: Document, completion: (() -> Void)? = nil) {
        if let source = doc.initialOperationSource {
            doc.initialOperationSource = nil
            doc.operationSourceSnapshot = source
            doc.operationSnapshotSourceID = doc.operationSourceID
            operationScript(doc, "setSource", source)
            completion?()
            return
        }
        guard let source = documents.first(where: { $0.id == (doc.operationSourceID ?? analysisSourceID) }), source.kind == "grid" else { doc.operationSnapshotSourceID = nil; operationScript(doc, "setSource", NSNull()); completion?(); return }
        doc.operationSnapshotSourceID = source.id
        guard !source.gridUnavailable else {
            invalidateOperationSource(doc, Self.stoppedWorksheetMessage)
            completion?()
            return
        }
        // With the worksheet in front, somebody may be typing in it.
        let script = "window.statsDirectGrid?.analysisSource(\(source === active))"
        source.web.evaluateJavaScript(script) { snapshot, error in
            guard self.documents.contains(where: { $0 === doc }) else { return }
            if source.gridUnavailable || !self.documents.contains(where: { $0 === source }) {
                self.invalidateOperationSource(doc, source.gridUnavailable ? Self.stoppedWorksheetMessage : "The source worksheet is no longer available.")
                completion?()
                return
            }
            if let snapshot=snapshot as? [String:Any], error == nil { doc.operationSourceSnapshot=snapshot; self.operationScript(doc, "setSource", snapshot) }
            else { self.operationError(doc, "The worksheet is still loading. Use Refresh worksheet when it is ready.") }
            completion?()
        }
    }
    private func returnToWorksheetForm(_ form: Document) {
        form.returningFromRangePick = true
        tabs.selectTabViewItem(form.item)
        form.returningFromRangePick = false
        window.makeFirstResponder(form.web)
    }
    private func endWorksheetSequence(_ form: Document) {
        guard let source = form.advancingWorksheetID else { return }
        form.advancingWorksheetID = nil
        if active?.id == source && !form.operationClosing { returnToWorksheetForm(form) }
    }
    func beginWorksheetRangePick(_ form: Document, _ body: [String: Any]) {
        guard let token = body["token"] as? String, let job = form.analysisJobID,
              let steps = body["steps"] as? [[String: Any]], (1...3).contains(steps.count) else { return }
        guard window.attachedSheet == nil, NSApp.modalWindow == nil else {
            endWorksheetSequence(form)
            operationScript(form, "worksheetRangesPicked", ["token": token, "error": "Finish the open dialog, then select the data again."])
            return
        }
        let advance = body["advanceOnPick"] as? Bool == true && body["selectionOnly"] as? Bool == true &&
            body["fieldOnly"] as? Bool != true
        let automatic = body["automatic"] as? Bool == true
        let continuing = advance && automatic && form.advancingWorksheetID != nil &&
            form.advancingWorksheetID == form.operationSnapshotSourceID && active?.id == form.advancingWorksheetID
        // After Back to form, keep later questions on the form until the user
        // explicitly selects in the worksheet again. Never steal another tab.
        let startOnWorksheet = advance && !form.worksheetPickerPaused && form.firstWorksheetRead == nil &&
            form.parentDocumentID == nil && !form.repeatAnalysis
        guard continuing || (active === form && (!automatic || startOnWorksheet)) else {
            form.advancingWorksheetID = nil
            operationScript(form, "worksheetRangesPicked", ["token": token])
            return
        }
        guard let grid = documents.first(where: { $0.id == form.operationSnapshotSourceID && $0.kind == "grid" }),
              !grid.gridUnavailable else {
            endWorksheetSequence(form)
            operationScript(form, "worksheetRangesPicked", ["token": token, "error": "The worksheet is no longer available."])
            return
        }
        if let previous = grid.worksheetRangePick, previous.formID != form.id {
            endWorksheetSequence(form)
            operationScript(form, "worksheetRangesPicked", ["token": token, "error": "Finish selecting ranges for the other analysis first."])
            return
        }
        let selectionOnly = body["selectionOnly"] as? Bool == true
        var request: [String: Any] = ["token": token, "steps": steps, "selectionOnly": selectionOnly,
                                      "advanceOnPick": advance,
                                      "allowsAreas": body["allowsAreas"] as? Bool == true, "minimum": body["minimum"] as? Int ?? 1]
        if advance { request["doubleClickMS"] = NSEvent.doubleClickInterval * 1000 }
        if continuing { request["continuing"] = true }
        if advance, let skip = body["skipLabel"] as? String { request["skipLabel"] = skip }
        grid.worksheetRangePick = (form.id, job, token, selectionOnly && body["fieldOnly"] as? Bool != true)
        grid.web.callAsyncJavaScript("return window.statsDirectGrid.startWorksheetRangePick(request)",
                                    arguments: ["request": request], in: nil, in: .page) { result in
            guard grid.worksheetRangePick?.token == token else { return }
            guard self.active === (continuing ? grid : form), form.analysisJobID == job else {
                form.advancingWorksheetID = nil
                self.dismissWorksheetRangePicker(for: form)
                return
            }
            switch result {
            case .success:
                form.advancingWorksheetID = nil
                if advance { form.worksheetPickerPaused = true }
                if !continuing { self.tabs.selectTabViewItem(grid.item) }
                self.window.makeFirstResponder(grid.web)
            case .failure:
                grid.worksheetRangePick = nil
                self.endWorksheetSequence(form)
                self.operationScript(form, "worksheetRangesPicked", ["token": token, "error": "The worksheet could not open the range picker."])
            }
        }
    }
    func finishWorksheetRangePick(_ grid: Document, _ body: [String: Any]) {
        guard let pick = grid.worksheetRangePick, (body["token"] as? String) == pick.token else { return }
        grid.worksheetRangePick = nil
        if let guide = propensityGuides.first(where: { $0.document.id == pick.formID }) {
            guide.picked(active === grid ? body["letters"] as? [String] : nil, from: grid)
            return
        }
        guard let form = documents.first(where: { $0.id == pick.formID && $0.analysisJobID == pick.jobID }),
              form.operationSnapshotSourceID == grid.id, !form.analysisCancelled else { return }
        var reply: [String: Any] = ["token": pick.token]
        guard active === grid else { operationScript(form, "worksheetRangesPicked", reply); return }
        if pick.updatesFormSource, body["skip"] as? Bool == true, body["advance"] as? Bool == true {
            form.advancingWorksheetID = grid.id
            operationScript(form, "worksheetRangesPicked", ["token": pick.token, "advance": true, "skip": true])
            return
        }
        if let ranges = body["ranges"] as? [[String: Any]] { reply["ranges"] = ranges }
        if let source = body["source"] as? [String: Any] {
            // A filter can make the required rows run past the end of the sheet.
            // Explain the change before the form tries to validate those bounds.
            // The grid still checks every revision again when it reads the values.
            if let first = form.firstWorksheetRead, let revision = source["pickedRevision"] as? [String: Any],
               first["document"] as? String != grid.id || first["workbook"] as? Int != revision["workbook"] as? Int {
                reply["error"] = "The worksheet changed after an earlier selection. Cancel and restart the analysis to use the updated data."
            } else if pick.updatesFormSource {
                form.operationSourceSnapshot = source
                operationScript(form, "setSource", source)
                if body["advance"] as? Bool == true,
                   source["pickedRevision"] != nil, source["slices"] == nil {
                    form.advancingWorksheetID = grid.id
                    reply["advance"] = true
                    operationScript(form, "worksheetRangesPicked", reply)
                    return
                }
            } else { reply["source"] = source }
        }
        returnToWorksheetForm(form)
        operationScript(form, "worksheetRangesPicked", reply)
    }
    func dismissWorksheetRangePicker(for form: Document) {
        for grid in documents where grid.worksheetRangePick?.formID == form.id {
            guard let pick = grid.worksheetRangePick else { continue }
            grid.worksheetRangePick = nil
            grid.web.callAsyncJavaScript("window.statsDirectGrid?.endWorksheetRangePick(token)", arguments: ["token": pick.token],
                                         in: nil, in: .page, completionHandler: nil)
            if let guide = propensityGuide(form) { guide.picked(nil) }
            else { operationScript(form, "worksheetRangesPicked", ["token": pick.token]) }
        }
    }
    // A form reads the worksheet columns it needs when a step is submitted (Grid/analysis-source.mjs).
    func fetchOperationColumns(_ doc: Document, _ body: [String: Any]) {
        guard let token = body["token"] else { return }
        let explicitRange = body["slices"] != nil || body["groupRanges"] != nil || body["revision"] != nil
        let sourceID = explicitRange ? doc.operationSnapshotSourceID : (doc.operationSourceID ?? analysisSourceID)
        guard let source = documents.first(where: { $0.id == sourceID }), source.kind == "grid" else {
            operationScript(doc, "columnData", ["token": token, "error": "The worksheet is no longer open. Use Refresh worksheet to choose another."]); return
        }
        let stopped = Self.stoppedWorksheetMessage
        guard !source.gridUnavailable else { operationScript(doc, "columnData", ["token": token, "error": stopped]); return }
        var request = body; request["action"] = nil; request["token"] = nil
        // The picker, Refresh worksheet and manual column lists all follow
        // the same rule. Check the first sheet in the grid as part of the
        // read, even when the next answer comes from another sheet.
        if let first = doc.firstWorksheetRead {
            guard first["document"] as? String == source.id else {
                operationScript(doc, "columnData", ["token": token, "error": "The workbook changed after an earlier selection. Cancel and restart the analysis to use the updated data."])
                return
            }
            request["earlierRead"] = first
        }
        let data: Data
        do { data = try JSONSerialization.checkedData(withJSONObject: request) }
        catch { operationScript(doc, "columnData", ["token": token, "error": error.localizedDescription]); return }
        source.web.evaluateJavaScript("window.statsDirectGrid.columnValues(\(String(decoding: data, as: UTF8.self)),\(source === active))") { value, error in
            guard self.documents.contains(where: { $0 === doc }) else { return }
            if source.gridUnavailable { self.operationScript(doc, "columnData", ["token": token, "error": stopped]) }
            else if !self.documents.contains(where: { $0 === source }) { self.operationScript(doc, "columnData", ["token": token, "error": "The source worksheet is no longer open."]) }
            else if let error { self.operationScript(doc, "columnData", ["token": token, "error": self.javaScriptMessage(error)]) }
            else if var result = value as? [String: Any] {
                result["token"] = token
                if var revision = result["revision"] as? [String: Any] { revision["document"] = source.id; result["revision"] = revision }
                self.operationScript(doc, "columnData", result)
            }
            else { self.operationScript(doc, "columnData", ["token": token, "error": "The worksheet is still loading. Use Refresh worksheet when it is ready."]) }
        }
    }
    func operationRequest(_ request: [String: Any], doc: Document, id: String) {
        // Ignore old polls after answering or cancelling a prompt.
        doc.operationRevision += 1; let revision = doc.operationRevision
        analysisRequest(request, entry: "statsdirect_operation") { result in
            guard doc.analysisJobID == id, doc.operationRevision == revision else { return }
            let starting = request["action"] as? String == "start"
            if starting { doc.operationStarting = false }
            switch result {
            case .failure(let error):
                self.endWorksheetSequence(doc)
                self.operationError(doc, error.localizedDescription)
                if starting {
                    doc.analysisJobID = nil
                    doc.scriptOwner?.rPane?.finishManagedScript("", error: error.localizedDescription)
                    // The form was told the run had started; give it a terminal state so it offers Run again.
                    self.operationScript(doc, "update", ["state": "failed", "error": error.localizedDescription, "history": []])
                    if doc.operationClosing { self.remove(doc) }
                } else if request["action"] as? String == "cancel" {
                    // A cancel the engine refuses still ends the run here, and the job is released if the engine has it, so that
                    // neither the form nor Close waits for an answer that will not come (reliability audit C3).
                    doc.analysisJobID = nil
                    self.analysisRequest(["action": "release", "id": id], entry: "statsdirect_operation") { _ in }
                    self.operationScript(doc, "update", ["state": "failed", "error": error.localizedDescription, "history": []])
                    if let owner = doc.scriptOwner { owner.rPane?.finishManagedScript("", error: error.localizedDescription, cancelled: true); self.remove(doc) }
                    else if doc.operationClosing { self.remove(doc) }
                } else if request["action"] as? String == "answer" {
                    // An answer the engine refuses leaves the run as it was, and this request has ended the earlier ones
                    // (operationRevision). Two answers can reach the engine for one step, as when the form's own reading of
                    // the selected data and a press of its button meet; the second is refused, and without this the form
                    // waited at "Starting analysis…" for a result that had already come. Ask for the run's state again: the
                    // form then shows the step the engine is at, or the result.
                    self.operationRequest(["action": "poll", "id": id], doc: doc, id: id)
                }
            case .success(let output):
                if starting && (doc.operationClosing || doc.analysisCancelled) { self.operationRequest(["action": "cancel", "id": id], doc: doc, id: id); return }
                var page = output
                if doc.advancingWorksheetID != nil, output["state"] as? String != "running" {
                    let prompt = output["prompt"] as? [String: Any]
                    if output["state"] as? String == "input", prompt?["kind"] as? String == "grid",
                       prompt?["error"] as? String == nil {
                        // The page decides whether the next question is a simple
                        // column read or needs a further decision on the form.
                        page["continuePicker"] = true
                    } else {
                        self.endWorksheetSequence(doc)
                    }
                }
                doc.operationHasSliceInput = output["usesSliceInput"] as? Bool == true
                self.operationScript(doc, "update", page)
                switch output["state"] as? String {
                case "complete", "cancelled", "failed":
                    doc.analysisJobID = nil
                    // A completed analysis stays open in the engine so follow-ons can start from it; it is
                    // released when the form reruns or closes.
                    if output["state"] as? String == "complete" { doc.completedJobID = id }
                    else { self.analysisRequest(["action": "release", "id": id], entry: "statsdirect_operation") { _ in } }
                    if let owner = doc.scriptOwner {
                        owner.rPane?.finishManagedScript(output["console"] as? String ?? "", error: output["error"] as? String, cancelled: doc.analysisCancelled)
                        if output["state"] as? String == "complete", !doc.analysisCancelled {
                            self.openOutputDocuments(doc, output["frames"] as? [[String: Any]] ?? [])
                            if let html = output["html"] as? String, !html.isEmpty { self.finishOperationReport(doc, output, frames: [], note: nil) }
                            else { self.tabs.selectTabViewItem(owner.item) }
                        }
                        self.remove(doc); return
                    }
                    if doc.operationClosing { self.remove(doc); return }
                    if output["state"] as? String == "complete", !doc.analysisCancelled {
                        if ["AnalysisOptions","MetaCalculationOptions","MetaPlotOptions"].contains(doc.operationName ?? ""), let defaults = output["analysisOptions"] as? [String: Any] {
                            UserDefaults.standard.set(defaults, forKey: SavedOptions.analysis)
                            self.status.stringValue = "Analysis defaults saved · Applied to new analyses"
                        } else if doc.operationName == "GraphicsOptions", let options = output["graphicsOptions"] as? [String: Any] {
                            UserDefaults.standard.set(options, forKey: SavedOptions.graphics)
                            self.status.stringValue = "Graphics options saved · Applied to new charts"
                        } else { self.showOperationReport(doc, output) }
                    }
                    else { self.status.stringValue = doc.title + (doc.analysisCancelled ? " cancelled" : " did not complete") }
                case "input": self.status.stringValue = doc.title + " · Waiting for input"
                default:
                    self.status.stringValue = output["progress"] as? String ?? "Running analysis…"
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.25) {
                        guard doc.analysisJobID == id, doc.operationRevision == revision else { return }
                        self.operationRequest(["action": "poll", "id": id], doc: doc, id: id)
                    }
                }
            }
        }
    }
    func showOperationReport(_ doc: Document, _ output: [String: Any]) {
        let frames = output["frames"] as? [[String: Any]] ?? []
        // As on Windows, output frames are written into the worksheet the analysis came from, at the
        // placement chosen in the form (the definition's default unless changed). A source that cannot
        // take them (lesson data, no open worksheet) or a refused write gets a new document instead.
        // Data entered in the form rather than selected from the worksheet goes to a new document unless the
        // user chose otherwise; an instant form, which recalculates on every edit, never writes back.
        let live = doc.operationSourceSnapshot?["lazy"] as? Bool == true && !doc.operationInputEntered
        let instant = doc.operationName.flatMap({ analysisCatalog[$0]?["instant"] as? Bool }) == true
        let sliceOutput = doc.operationSliceOutput
        // One range: the results belong to the document and sheet the analysis read, whichever the form shows now.
        let read = sliceOutput == nil ? doc.operationInputRevision : nil
        let placement: String
        if instant || doc.operationReportDestination != nil { placement = "new" }
        else { placement = doc.outputPlacement ?? (live ? (output["placement"] as? String ?? "new") : "new") }
        let sourceID = sliceOutput?.documentID ?? (read?["document"] as? String) ?? doc.operationSourceID ?? doc.operationSnapshotSourceID
        if placement != "new", !frames.isEmpty, let source = documents.first(where: { $0.id == sourceID }), source.kind == "grid" {
            var request: [String: Any] = ["frames": frames, "placement": placement]
            if let sliceOutput {
                request["sliceTarget"] = sliceOutput.target
            } else {
                if let range = doc.operationInputRange { request["range"] = range }
                if let read {
                    request["revision"] = read; request["sheet"] = read["sheetIndex"]; request["sheetName"] = read["sheetName"]
                } else {
                    if let sheet = doc.operationSourceSnapshot?["sheet"] { request["sheet"] = sheet }
                    if let name = doc.operationSourceSnapshot?["sheetName"] { request["sheetName"] = name }
                }
            }
            self.writeAnalysisFrames(request, to: source) { result in
                switch result {
                case .success(let value):
                    let written = value as? [String: Any]
                    let message = written?["message"] as? String ?? "The results were written into the worksheet."
                    // A follow-on of this run writes beside the same columns, wherever this write has moved them.
                    let moved = written?["input"] as? [Int] ?? []
                    if var revision = written?["revision"] as? [String: Any] {
                        if let sliceOutput {
                            var target = sliceOutput.target
                            target["revision"] = revision
                            if !moved.isEmpty { target["columns"] = moved }
                            doc.operationSliceOutput = (sliceOutput.documentID, target)
                        } else {
                            revision["document"] = source.id; doc.operationInputRevision = revision
                            if !moved.isEmpty { doc.operationInputRange?["columns"] = moved }
                        }
                    }
                    // The worksheet's columns may have moved: the form's snapshot is refreshed so a rerun sees them. The record of
                    // the run was written at the report step, before this write-back, so when the output was inserted before the
                    // analysed columns its pointers name those columns where they were. Windows does the same (frmSpreadsheetGear
                    // inserts the output's columns with range.Insert, and its template writes the record at the report step, before
                    // the output-frame step), so the pointers are left as recorded rather than shifted here: a change for both.
                    if doc.parentDocumentID != nil {
                        // Its next follow-on still uses this fit's original sheet,
                        // even if the user is now viewing another worksheet.
                        self.finishOperationReport(doc, output, frames: [], note: message)
                    } else {
                        self.refreshOperationSource(doc) { self.finishOperationReport(doc, output, frames: [], note: message) }
                    }
                case .failure(let error):
                    let reason = self.pageMessage(error)
                    self.openOutputDocuments(doc, frames) { refusal in
                        let copy = refusal.map { $0.hasPrefix("The worksheet changed after the analysis read it") ? ", without the original columns." : ", without the original columns. " + $0 } ?? "."
                        self.finishOperationReport(doc, output, frames: frames, note: "The results could not be written into the worksheet (\(reason)). They were opened in a new document instead" + copy)
                    }
                }
            }
            return
        }
        // A worksheet to write into that is no longer open (the one the analysis read was closed): the results open alone.
        let gone = placement != "new" && !frames.isEmpty && live
        openOutputDocuments(doc, frames) { refusal in
            var notes: [String] = []
            if gone { notes.append("The worksheet the analysis read is no longer open, so the results opened in a new document.") }
            if let refusal { notes.append("The results opened in a new worksheet without the original columns. " + refusal) }
            self.finishOperationReport(doc, output, frames: frames, note: notes.isEmpty ? nil : notes.joined(separator: " "))
        }
    }
    // The operation's output frames open side by side in one new worksheet document, as Windows holds them in the one sheet
    // the user picked (with the source columns beside them when the operation derives columns).
    // `copied` gets nil when the source columns were copied beside the results or none were to be, otherwise why the results
    // opened alone.
    func openOutputDocuments(_ doc: Document, _ frames: [[String: Any]], copied: ((String?) -> Void)? = nil) {
        guard let frame = combinedOutputFrame(frames) else { copied?(nil); return }
        let title = "\(doc.title) · Data"
        // The source columns go beside the results only when every frame has one value per selected row (frames of unequal
        // length would otherwise be aligned by the longest); the operations that derive columns write one frame.
        let aligned = frames.filter { ($0["columns"] as? Int ?? 0) > 0 }.allSatisfy { ($0["rows"] as? Int) == (frame["rows"] as? Int) }
        let plan = aligned && !doc.operationHasSliceInput && doc.includeSourceColumns && supportsDerivedWorksheet(doc.operationName ?? "") ? derivedWorksheet(source:doc.operationSourceSnapshot,range:doc.operationInputRange,frame:frame) : nil
        func open(_ sheet: [String: Any], snapshotID: String?) {
            let dataDoc = self.newDocument(kind: "grid", title: title, url: self.root.appendingPathComponent("Grid/index.html"))
            var sheet = sheet
            if let snapshotID { sheet["snapshot"] = SnapshotStore.shared.url(for: snapshotID); dataDoc.snapshotIDs.append(snapshotID) }
            dataDoc.pendingWorkbook = ["name": title, "sheets": [sheet], "formulaCount": 0]
            dataDoc.workbookName = "\(doc.title).xlsx"; dataDoc.gridDirty = true
        }
        // The source worksheet's columns are copied beside the result through a typed snapshot.
        // They come from the document and sheet the analysis read, unchanged since (the grid checks), and only while the form's
        // source still describes that sheet, whose layout the plan follows. A column holding a formula result that may be out of
        // date or was never saved is not copied either (the grid refuses it). Otherwise the results open alone.
        if let plan, var columns = plan.sourceColumns {
            let read = doc.operationInputRevision
            guard let source = documents.first(where: { $0.id == (read?["document"] as? String ?? doc.operationSourceID ?? analysisSourceID) }), source.kind == "grid" else {
                open(frame, snapshotID: nil); copied?("The worksheet the analysis read is no longer open."); return
            }
            if let read {
                guard doc.operationSnapshotSourceID == source.id, doc.operationSourceSnapshot?["sheet"] as? Int == read["sheetIndex"] as? Int,
                      doc.operationSourceSnapshot?["sheetName"] as? String == read["sheetName"] as? String else {
                    open(frame, snapshotID: nil); copied?("The form now shows a different worksheet from the one the analysis read."); return
                }
                columns["revision"] = read; columns["sheet"] = read["sheetIndex"]; columns["sheetName"] = read["sheetName"]
            }
            source.web.callAsyncJavaScript("return window.statsDirectGrid.snapshotColumns(request)", arguments: ["request": columns], in: nil, in: .page) { result in
                if case .success(let value) = result, let info = value as? [String: Any], let id = info["id"] as? String { open(plan.sheet, snapshotID: id); copied?(nil) }
                else {
                    open(frame, snapshotID: nil)
                    if case .failure(let error) = result { copied?(self.pageMessage(error)) } else { copied?(nil) }
                }
            }
        } else { open(plan?.sheet ?? frame, snapshotID: nil); copied?(nil) }
    }
    func finishOperationReport(_ doc: Document, _ output: [String: Any], frames: [[String: Any]], note: String?) {
        let resultID = UUID().uuidString
        let html = output["html"] as? String ?? ""
        let body = """
        <section class="engine-report">\(html.isEmpty ? "<p>Completed successfully.\({ let tables = frames.filter { ($0["columns"] as? Int ?? 0) > 0 }.count; return tables == 0 ? "" : tables == 1 ? " The data opened in a new worksheet document." : " \(tables) data tables opened side by side in a new worksheet document." }())</p>" : html)\(note.map { "<p class=\"note\">\(htmlEscape($0))</p>" } ?? "")</section>
        """
        let operation = doc.operationName ?? ""
        let instant = doc.operationName.flatMap({ analysisCatalog[$0]?["instant"] as? Bool }) == true
        // The engine's record of the run (its pointers to the worksheet columns with their hashes, the settings and the results)
        // comes with the completed output, as does whether the shared recipes cover that record; the entry is titled by the
        // record's friendly name, as on Windows, so its R script is headed by it.
        let record = output["record"] as? String
        let entry = ReportEntry(id: resultID, title: record.flatMap(RunRecordR.title(of:)) ?? recordTitle(doc), operation: operation, body: body,
                                record: record, recipe: output["recipe"] as? Bool ?? false, helpPath: methodHelpPath(doc))
        if instant { previewResult(entry, in: doc) }
        // Reliability audit D2 (Codex's retest of 690c4451): a result that could not be placed, as when the report is full, ends the run
        // there. Start another run does not begin again with nothing delivered, and the source worksheet keeps its selection.
        else if appendOperationReport(entry, from: doc) == nil { return }
        if doc.repeatAnalysis, !instant, doc.parentDocumentID == nil, !doc.analysisCancelled {
            // Start a fresh acquisition after the report/write-back has finished.
            // Clearing selection prevents automatic input from replaying forever.
            func repeatNow() {
                guard self.documents.contains(where: { $0 === doc }), doc.repeatAnalysis else { return }
                self.refreshOperationSource(doc) {
                    self.operationScript(doc, "prepareRepeat", NSNull())
                    self.tabs.selectTabViewItem(doc.item)
                    self.startOperation(doc)
                }
            }
            if let source = documents.first(where: { $0.id == doc.operationSourceID }), source.kind == "grid" {
                source.web.evaluateJavaScript("window.statsDirectGrid.clearSelection()") { _, error in
                    if let error { self.operationError(doc, "Repeat stopped: " + error.localizedDescription); doc.repeatAnalysis = false }
                    else { repeatNow() }
                }
            } else { repeatNow() }
        }
    }
    // The operation's friendly name: the catalogue's title, else a follow-on's, else the operation name.
    func recordTitle(_ doc: Document) -> String {
        let operation = doc.operationName ?? ""
        return analysisCatalog[operation]?["title"] as? String ?? doc.followOnDefinition?["title"] as? String ?? operation
    }
}
