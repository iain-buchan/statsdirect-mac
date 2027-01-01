import Cocoa
import WebKit

/// One question's access is limited to documents that were already open when Send was pressed.
@MainActor final class LearningWorkspace {
    unowned let viewer: Viewer
    weak var learner: Document?
    let requestID: String
    private(set) var allowed: Set<String> = []
    private let candidates: [Document]
    private let versions: [String:Int]
    private let consentRevision: Int
    private var choice: String
    let sourceID: String?
    var datasets: [String:(document:String, version:Int, value:[String:Any])] = [:]
    var results: [String:[String:Any]] = [:]
    var sources: [String] = []
    private var scriptSnapshots: [String:[String:Any]] = [:]
    private(set) var rSource = ""
    private(set) var rData = ""
    /// Why the question went without the cells of its approved workbook, for the page to say as the question goes and where
    /// the reply ends (Windows 5.4.13, QuestionContext.SnapshotNotice).
    private(set) var snapshotNotice: String?
    /// True once `sharedHistory` has returned the lesson's own part of the conversation, which a conversation with Microsoft
    /// Copilot about the lesson may continue.
    private(set) var lessonHistoryWhole = false
    var calculationBusy = false
    init(_ viewer: Viewer, _ learner: Document, _ requestID: String) {
        self.viewer = viewer; self.learner = learner; self.requestID = requestID
        consentRevision=viewer.aiSharing.revision
        let selected = learner.learningSourceID
        choice = selected
        candidates = TutorPolicy.disabled || selected == "__none__" ? [] : viewer.documents.filter{$0.kind != "learn" && !$0.isLocalTool && (selected.isEmpty || $0.id == selected)}
        versions = Dictionary(uniqueKeysWithValues:candidates.map{($0.id,$0.gridVersion)})
        sourceID = learner.learningSourceID.isEmpty ? viewer.learningLastDocumentID : learner.learningSourceID
    }
    func authorize(confirm: (([Document]) async -> LearningSharingDecision)? = nil) async throws {
        try check()
        learner?.learningSharedReplies[requestID] = ([], viewer.aiSharing.historyRevision)
        guard !candidates.isEmpty, allowed.isEmpty else { return }
        let dataIDs=Set(candidates.filter{$0.kind=="grid"}.map(\.id))
        let reused=viewer.aiSharing.accepts(dataIDs)
        let decision = if let confirm { await confirm(candidates) } else if reused { LearningSharingDecision.share } else { await viewer.confirmLearningSharing(candidates) }
        try check()
        switch decision {
        case .cancel: throw ChatGPTTutor.Failure(message:"Document sharing cancelled. No question or document context was sent.")
        case .lessonsOnly:
            choice = "__none__"; learner?.learningSourceID = choice
        case .share:
            for doc in candidates {
                guard viewer.documents.contains(where:{$0 === doc}), doc.gridVersion == versions[doc.id] else { throw ChatGPTTutor.Failure(message:"A document changed while you reviewed sharing. Send again to review the current documents.") }
            }
            guard let learner else { throw CancellationError() }
            try await viewer.recordLearningSharing(learner,requestID,candidates,reused:reused)
            try check()
            viewer.aiSharing.approve(dataIDs)
            if !reused { viewer.aiSharing.shareDocument=true;viewer.aiSharing.shareWorkbook = !dataIDs.isEmpty }
            allowed = Set(candidates.map(\.id))
            learner.learningSharedReplies[requestID] = (allowed, viewer.aiSharing.historyRevision)
            for doc in candidates {
                if let pane=doc.rConsolePane {
                    let source=pane.sourceText, output=pane.outputText
                    rSource += source + "\n\n"
                    scriptSnapshots[doc.id] = ["title":doc.title,"kind":"script","language":"R","script":String(source.prefix(12000)),"output":String(output.suffix(16000)),"truncated":source.count > 12000 || output.count > 16000,"running":pane.isBusy,"snapshot":true]
                } else if let pane=doc.rPane {
                    if pane.language == "R" { rSource += pane.editor.string + "\n\n" }
                    scriptSnapshots[doc.id] = ["title":doc.title,"kind":"script","language":pane.language,"script":String(pane.editor.string.prefix(12000)),"output":String(pane.console.string.suffix(16000)),"truncated":pane.editor.string.count > 12000 || pane.console.string.count > 16000,"running":pane.isRunning,"snapshot":true]
                }
            }
        }
    }
    func check() throws {
        try TutorPolicy.check()
        try Task.checkCancellation()
        guard candidates.isEmpty || viewer.aiSharing.revision==consentRevision else { throw ChatGPTTutor.Failure(message:"The selected data document changed. Confirm sharing for the new document before sending again.") }
        guard let learner, viewer.documents.contains(where:{$0 === learner}), learner.learningRequestID == requestID, learner.learningSourceID == choice else { throw CancellationError() }
    }
    func document(_ id: String) throws -> Document {
        try check()
        guard allowed.contains(id), let doc = viewer.documents.first(where:{$0.id == id}) else { throw ChatGPTTutor.Failure(message:"That document is no longer available to this question. Use the current workspace list.") }
        guard doc.kind != "grid" || doc.gridVersion == versions[id] else { throw ChatGPTTutor.Failure(message:"The worksheet changed after sharing was confirmed. Send a new question to review its current contents.") }
        return doc
    }
    func remember(_ text: String) { if !sources.contains(text) { sources.append(text) } }
    /// What goes with a question to any provider, by the rules of Windows' LessonHistory. The page has kept to the part of the
    /// lesson that went to this account. A reply can still quote a document that has since been deselected: it and what came
    /// before it stay on this Mac unless that permission still stands. The page also saves a question before its sharing is
    /// confirmed, so an earlier question without an answer may never have been sent: it stays in the learning record alone.
    /// `copilotChallenge`: for a lesson's conversation with Microsoft Copilot that shares no document, the lesson's opening
    /// challenge. The page repeats the lesson's title on every turn and begins with that challenge (after its welcome, on
    /// the first lesson), and the title and challenge already travel in the lesson's context: the copy that goes leaves out
    /// only those confirmed repeats and the welcome, and the saved record is unchanged (Windows 5.4.13, LessonHistory).
    func sharedHistory(_ messages: [[String:String]], lesson: String, userMessageID: String,
                       copilotChallenge: String? = nil) -> [[String:String]] {
        lessonHistoryWhole = false
        let question = Array(messages.suffix(1))
        guard let learner, !userMessageID.isEmpty,
              let saved = learner.learningState?["conversation"] as? [[String:Any]] else { return question }
        let transcript = saved.filter { ($0["lessonId"] as? String ?? "epidemiology") == lesson }
        guard transcript.count >= messages.count, transcript.last?["id"] as? String == userMessageID else { return question }
        // A reply stopped part-way names no documents, so the record of what was confirmed for its question answers for it.
        let confirmed = Set((learner.learningState?["sharingConsents"] as? [[String:Any]] ?? []).compactMap { $0["requestID"] as? String })
        let rows = Array(transcript.suffix(messages.count))
        func mayGo(_ entry: [String:Any]) -> Bool {
            guard entry["role"] as? String == "assistant" else { return true }
            let id = entry["id"] as? String ?? ""
            if let proof = learner.learningSharedReplies[id] {
                return proof.documents.isEmpty || proof.revision == viewer.aiSharing.historyRevision && proof.documents.isSubset(of:allowed)
            }
            return (entry["workspaceSources"] as? [String] ?? []).isEmpty && !confirmed.contains(id)
        }
        let start = rows.lastIndex { !mayGo($0) }.map { $0 + 1 } ?? 0
        let going = rows.indices[start...].filter { index in
            guard index + 1 < rows.count, rows[index]["role"] as? String == "user" else { return true }
            let next = rows[index + 1]
            return next["role"] as? String == "assistant" && next["lessonPrompt"] as? Bool != true
        }
        lessonHistoryWhole = true
        guard let copilotChallenge else { return going.map { messages[$0] } }
        var outgoing = [[String:String]]()
        for index in going {
            var message = messages[index]
            let saved = rows[index], text = saved["text"] as? String ?? "", title = saved["lessonTitle"] as? String ?? ""
            if !title.isEmpty, saved["role"] as? String == message["role"], message["text"] == "[Lesson context: \(title)]\n\(text)" {
                message["text"] = text
            }
            // A leading answer that is not the last row, with nothing kept before it, is left out when it is the lesson's own
            // challenge, or the page's welcome before it on the first lesson: a "Study guide" row of no lesson, sent as saved.
            if outgoing.isEmpty, index < messages.count - 1, message["role"] == "assistant" {
                let challenge: Bool = !copilotChallenge.isEmpty && message["text"] == copilotChallenge
                let welcome: Bool = saved["source"] as? String == "Study guide" && (saved["lessonId"] as? String ?? "").isEmpty
                    && message["text"] == text
                if saved["lessonPrompt"] as? Bool == true ? challenge : welcome { continue }
            }
            outgoing.append(message)
        }
        return outgoing
    }

    /// A provider without tools receives one approved, focused document. Never dump the
    /// workspace or forward HTML controls when a service cannot request tools.
    func approvedSnapshot() async throws -> ApprovedAIContext {
        try check()
        // Authorisation may cover several open documents. A snapshot can
        // include just the focused one, including in its local Open in R replay.
        rSource = ""
        let focus = allowed.count == 1 ? allowed.first : sourceID
        guard let sourceID = focus, allowed.contains(sourceID) else {
            return ApprovedAIContext(validate:{ [self] in try check() },check:{ [self] in try check() })
        }
        let doc = try document(sourceID)
        if doc.kind == "grid", candidates.filter({ $0.kind == "grid" && allowed.contains($0.id) }).count != 1 {
            throw ChatGPTTutor.Failure(message:"In Tutor context, choose one workbook and select a visible range for " + viewer.aiService.provider.name + ".")
        }
        guard ["grid","r","report"].contains(doc.kind) else {
            return ApprovedAIContext(validate:{ [self] in try check() },check:{ [self] in try check() })
        }
        let source = ScriptAIContext(viewer:viewer,script:doc.kind == "r" ? doc : nil,
            workbook:doc.kind == "grid" ? doc : nil, report:doc.kind == "report" ? doc : nil,
            usesSessionConsent:false,active:{ [weak self] in self?.allowed.contains(sourceID) == true })
        let snapshot = try await source.approvedSnapshot()
        snapshotNotice = source.snapshotNotice
        try check()
        return ApprovedAIContext(records:snapshot.records,validate:{ [self] in
            try await snapshot.validate()
            _ = try document(sourceID)
        },check:{ [self] in
            try snapshot.check()
            _ = try document(sourceID)
        },delivered:{ [self] in
            snapshot.delivered()
            if !snapshot.records.isEmpty {
                // R code and data are kept for a reply only with what was sent for it: a worksheet left out leaves none.
                rSource = source.rSource
                rData = source.rData
                learner?.learningSharedReplies[requestID] = ([doc.id], viewer.aiSharing.historyRevision)
                remember(doc.title)
            } else if doc.kind == "grid", source.snapshotNotice != nil {
                // The reply names the workbook that was approved and says that none of its cells went (Windows 5.4.13).
                remember(doc.title + " (no cells sent)")
            }
        })
    }
    func overview() async throws -> [String:Any] {
        try check()
        var rows: [[String:Any]] = []
        for doc in viewer.documents where allowed.contains(doc.id) {
            _ = try document(doc.id)
            var row: [String:Any] = ["documentId":doc.id,"title":doc.title,"kind":doc.kind,"focused":doc.id == sourceID]
            if let snapshot = scriptSnapshots[doc.id] { row["kind"]="script";row["language"]=snapshot["language"] }
            if let operation = doc.operationName { row["operation"] = operation }
            if doc.kind == "grid" {
                do { row["worksheet"] = try await viewer.learningJavaScript(doc,"window.statsDirectGrid.tutorInfo()") }
                catch { row["status"] = "Worksheet is loading" }
            }
            rows.append(row)
        }
        try check()
        return ["documents":rows,"focusedDocumentId":allowed.contains(sourceID ?? "") ? sourceID! : "","sharing":allowed.isEmpty ? "Lessons only: no application documents are available." : "Only the listed documents were confirmed for this question. Read values using their IDs. Bundled lesson data are separate from open worksheets."]
    }
    func call(_ name: String, _ arguments: [String:Any]) async throws -> [String:Any] {
        try check()
        guard let spec = TutorTools.definitions.first(where:{$0["name"] as? String == name}),
              let schema = spec["inputSchema"] as? [String:Any], let properties = schema["properties"] as? [String:Any],
              Set(arguments.keys).isSubset(of:Set(properties.keys)),
              (schema["required"] as? [String] ?? []).allSatisfy({arguments[$0] != nil}) else { throw ChatGPTTutor.Failure(message:"Invalid StatsDirect tool arguments.") }
        if let learner { viewer.learningScript(learner,"toolActivity",["id":requestID,"text":name == "statsdirect_run_analysis" ? "Calculating with the StatsDirect engine…" : "Reading StatsDirect context…"]) }
        switch name {
        case "statsdirect_workspace": return try await overview()
        case "statsdirect_read_data":
            let doc = try document(arguments["documentId"] as? String ?? "")
            guard doc.kind == "grid" else { throw ChatGPTTutor.Failure(message:"Choose a worksheet document.") }
            let version = doc.contentVersion
            var options = arguments; options.removeValue(forKey:"documentId")
            let json = String(decoding:try JSONSerialization.data(withJSONObject:options),as:UTF8.self)
            var data = try await viewer.learningJavaScript(doc,"window.statsDirectGrid.tutorData(\(json))")
            try check()
            guard doc.contentVersion == version else { throw ChatGPTTutor.Failure(message:"The worksheet changed while reading it. Read the range again.") }
            try ScriptAIContext.refuseUnavailable(data)
            // Titles that are only column positions are named as such, as in the AI panes and on Windows (5.4.4).
            if let note = ScriptAIContext.titleNote(data) { data["columnTitles"] = note }
            let id = UUID().uuidString
            data["datasetId"] = id; data["documentId"] = doc.id
            let code = try ConversationRScript.dataset(data)
            data["rCode"] = code; rData += code + "\n"
            ConversationRScript.removeLocalFields(&data)
            datasets[id] = (doc.id,version,data)
            let source = "\(data["workbook"] ?? doc.title) · \(data["sheet"] ?? "") · \(data["range"] ?? "") · \(data["rowCount"] ?? 0) rows"
            remember(source)
            if let learner { viewer.learningScript(learner,"toolActivity",["id":requestID,"text":"Using: " + source]) }
            return data
        case "statsdirect_read_document":
            let doc = try document(arguments["documentId"] as? String ?? "")
            guard ["report","help","operation","analysis","r"].contains(doc.kind) else { throw ChatGPTTutor.Failure(message:"Use read_data for worksheet values.") }
            remember(doc.title)
            if let snapshot = scriptSnapshots[doc.id] { return snapshot }
            var value = try await viewer.learningJavaScript(doc,"({text:document.body.innerText.slice(0,18000),truncated:document.body.innerText.length>18000,fields:Array.from(document.querySelectorAll('input:not([type=hidden]),select,textarea')).slice(0,80).map(x=>({name:x.name||x.id,value:x.value,checked:x.checked}))})")
            if doc.kind == "operation" { value["inputs"] = try await viewer.learningJavaScript(doc,"window.statsDirectOperation.tutorSnapshot()") }
            if doc.kind == "analysis" { value["inputs"] = try await viewer.learningJavaScript(doc,"window.statsDirectChiSquare.tutorSnapshot()") }
            try check()
            value["title"] = doc.title; value["kind"] = doc.kind; value["operation"] = doc.operationName
            if let report = doc.pendingResult { value["instantResult"] = Self.plain(report.body) }
            return value
        case "statsdirect_method_help":
            guard let operation = arguments["operation"] as? String, let path = viewer.analysisCatalog[operation]?["help"] as? String else { throw ChatGPTTutor.Failure(message:"Choose a method ID from the catalogue.") }
            guard let file = viewer.bundledMethodHelpFile(path) else { throw ChatGPTTutor.Failure(message:"The bundled method page is unavailable.") }
            let raw = try String(contentsOf:file,encoding:.utf8)
            remember("StatsDirect help · " + operation)
            return ["operation":operation,"text":Self.plain(raw),"boundedExcerpt":true]
        case "statsdirect_run_analysis":
            guard let datasetID = arguments["datasetId"] as? String, let saved = datasets[datasetID],
                  let operation = arguments["operation"] as? String, TutorTools.operations.contains(operation) else { throw ChatGPTTutor.Failure(message:"Read the actual worksheet range first, then supply its datasetId and a supported method.") }
            let doc = try document(saved.document)
            guard doc.contentVersion == saved.version else { throw ChatGPTTutor.Failure(message:"The worksheet has changed. Read the data again before calculating.") }
            let agreement = arguments["agreement"] as? Bool ?? false
            let key = operation + datasetID + String(agreement) + (arguments["studyType"] as? String ?? "")
            if let result = results[key] { return result }
            guard !calculationBusy else { throw ChatGPTTutor.Failure(message:"A calculation is already running for this question. Wait for its result.") }
            calculationBusy = true; defer { calculationBusy = false }
            // The same cells as an analysis form reads them, in which a date or a time also has its number.
            var dataset = saved.value
            if var columns = dataset["columns"] as? [[String:Any]] {
                let indexes: [Any] = columns.map { $0["index"] ?? 0 }
                let sheet: Any = dataset["sheetIndex"] ?? 0, name: Any = dataset["sheet"] ?? "", first: Any = dataset["firstRow"] ?? 0, last: Any = dataset["lastRow"] ?? 0
                let request: [String:Any] = ["sheet":sheet,"sheetName":name,"columns":indexes,"first":first,"last":last]
                let json = String(decoding:try JSONSerialization.data(withJSONObject:request),as:UTF8.self)
                let current = try await viewer.learningJavaScript(doc,"window.statsDirectGrid.columnValues(\(json),\(doc === viewer.active))"), read = current["columns"] as? [[String:Any]] ?? []
                try check()
                guard doc.contentVersion == saved.version, read.count == columns.count else { throw ChatGPTTutor.Failure(message:"The worksheet has changed. Read the data again before calculating.") }
                for i in columns.indices { columns[i]["values"] = read[i]["values"]; columns[i]["serials"] = read[i]["serials"]; columns[i]["textRows"] = read[i]["textRows"]; columns[i]["date1904"] = read[i]["date1904"] }
                dataset["columns"] = columns; dataset["visibleRows"] = current["visibleRows"]
            }
            // The workbook's name and path as the Document holds them go with the dataset, so the record of the run points at the
            // file as a form run's does.
            let output = try await TutorTools.run(operation:operation,dataset:dataset,agreement:agreement,studyType:arguments["studyType"] as? String,workbookName:doc.workbookName,workbookPath:doc.workbookSourceURL?.path,preferences:SavedOptions.forRun) { [viewer] input in
                try await withCheckedThrowingContinuation { continuation in viewer.analysisRequest(input,entry:"statsdirect_operation") { continuation.resume(with:$0) } }
            }
            try check()
            guard doc.contentVersion == saved.version else { throw ChatGPTTutor.Failure(message:"The worksheet changed during calculation. Read and calculate the current data again.") }
            // The engine's record of the run, as a form-run analysis keeps it, titles the entry; the tool result below does not
            // carry the record (it names file paths).
            let record = output["record"] as? String
            let title = record.flatMap(RunRecordR.title(of:)) ?? viewer.analysisCatalog[operation]?["title"] as? String ?? operation
            let id = UUID().uuidString, html = output["html"] as? String ?? ""
            let previous = viewer.learningLastDocumentID
            let report = try viewer.addResult(ReportEntry(id:id,title:title,operation:operation,body:html,record:record,recipe:output["recipe"] as? Bool ?? false,helpPath:viewer.analysisCatalog[operation]?["help"] as? String))
            viewer.learningLastDocumentID = previous
            if let learner { viewer.tabs.selectTabViewItem(learner.item) }
            let result: [String:Any] = ["state":"complete","operation":operation,"engineVersion":viewer.engineVersion,"datasetId":datasetID,"report":report.title,"reportId":report.id,"resultId":id,"text":Self.plain(html),"inputHistory":output["history"] ?? [],"values":output["values"] ?? [:],"hasSVG":html.contains("<svg")]
            results[key] = result; remember("\(title) · StatsDirect \(viewer.engineVersion) · \(report.title)")
            return result
        case "statsdirect_open_analysis":
            let doc = try document(arguments["documentId"] as? String ?? "")
            guard doc.kind == "grid", let operation = arguments["operation"] as? String, operation != "AnalysisOptions", let definition = viewer.analysisCatalog[operation], definition["unavailable"] == nil else { throw ChatGPTTutor.Failure(message:"Choose an available analysis method and worksheet.") }
            viewer.analysisSourceID = doc.id
            let item = NSMenuItem(); item.representedObject = operation
            viewer.openAnalysisOperation(item)
            remember("Opened " + (definition["title"] as? String ?? operation))
            return ["state":"awaiting_user_input","operation":operation,"message":"The analysis form is open with this worksheet as its source. No calculation has been completed by this tool."]
        default: throw ChatGPTTutor.Failure(message:"Unknown StatsDirect tool.")
        }
    }
    static func plain(_ html: String) -> String {
        String(html.replacingOccurrences(of:"(?is)<(script|style|svg)\\b[^>]*>.*?</\\1>",with:"",options:.regularExpression)
            .replacingOccurrences(of:"<[^>]+>",with:" ",options:.regularExpression)
            .replacingOccurrences(of:"&nbsp;",with:" ").replacingOccurrences(of:"&lt;",with:"<").replacingOccurrences(of:"&gt;",with:">").replacingOccurrences(of:"&amp;",with:"&")
            .replacingOccurrences(of:"[ \\t]+",with:" ",options:.regularExpression).prefix(18000))
    }
}

extension Viewer {
    func learningJavaScript(_ doc: Document, _ script: String) async throws -> [String:Any] {
        let web = doc.web
        return try await withCheckedThrowingContinuation { continuation in
            web.evaluateJavaScript(script) { value,error in
                if doc.web !== web || !self.documents.contains(where:{$0 === doc}) { continuation.resume(throwing:ChatGPTTutor.Failure(message:"The document was reopened or closed. Please try again.")) }
                else if let error { continuation.resume(throwing:error) }
                else if let value = value as? [String:Any] { continuation.resume(returning:value) }
                else { continuation.resume(throwing:ChatGPTTutor.Failure(message:"The document is still loading. Return to it and try again.")) }
            }
        }
    }
    func refreshLearningWorkspace(_ doc: Document) {
        guard doc.learningTask == nil else { return }
        doc.learningContextRevision += 1; let revision = doc.learningContextRevision
        let sourceID = doc.learningSourceID.isEmpty ? learningLastDocumentID : doc.learningSourceID
        let source = documents.first(where:{$0.id == sourceID})
        let choices = documents.filter{$0.kind != "learn" && !$0.isLocalTool}.map{["id":$0.id,"title":$0.title,"kind":$0.kind]}
        Task { @MainActor in
            var label = TutorPolicy.disabled ? "Online tutor disabled · local learning is available" : doc.learningSourceID == "__none__" ? (aiService.provider == .gemini ? "Question only · no documents" : "Lessons only · open documents are not shared") : doc.learningSourceID.isEmpty ? "All open documents · session sharing applies" : source.map{"Selected context: " + $0.title} ?? "Selected document is closed · choose another context"
            if doc.learningSourceID != "__none__" { label += aiSharing.accepted ? " · sharing accepted for this app session" : " · confirmation required" }
            if let source, source.kind == "grid", doc.learningSourceID != "__none__", !TutorPolicy.disabled {
                do {
                    // A local preview needs only metadata, not an unconfirmed cell read.
                    let info = try await learningJavaScript(source,"window.statsDirectGrid.tutorInfo()")
                    if let index = info["activeSheet"] as? Int, let sheet = (info["sheets"] as? [[String:Any]])?.first(where: { $0["index"] as? Int == index }) {
                        label += " · " + (sheet["name"] as? String ?? "Worksheet")
                    }
                } catch { label += " · worksheet is loading" }
            }
            guard doc.learningContextRevision == revision, doc.learningTask == nil else { return }
            learningScript(doc,"workspace",["choice":doc.learningSourceID,"choices":choices,"label":label])
        }
    }
}
