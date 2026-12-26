import Cocoa
import WebKit
import UniformTypeIdentifiers

// The Learning page talks to its host through window.statsDirectHost (Learn/HOST-CONTRACT.md); on the Mac it forwards to the WebKit message handler.
// What people type there stays as typed: a name, a course title or a search is never corrected, and a question or an answer is marked but not
// changed. A change also took the click that ended the word, on Ask for instance.
// Before the right-click menu opens, the page says whether the pointer is over the tutor's conversation and an answer from the AI stands
// there, which can then be reported to StatsDirect (Windows 5.4.30). A study guide is no answer from the AI.
let learningHostScript = WKUserScript(source: """
window.statsDirectHost={platform:'mac',postMessage:body=>window.webkit?.messageHandlers?.statsDirectLearn?.postMessage(body)};
addEventListener('focusin',event=>{
  const field=event.target;
  if(field.matches?.('textarea'))field.setAttribute('autocorrect','off');
  else if(field.matches?.('input'))field.setAttribute('spellcheck','false');
},true);
addEventListener('contextmenu',event=>{
  const answered=[...document.querySelectorAll('#messages .message:not(.user) .message-label')].some(label=>!label.textContent.startsWith('STUDY GUIDE'));
  window.webkit?.messageHandlers?.statsDirectLearn?.postMessage({action:'answerMenu',answer:answered&&!!event.target.closest?.('.chat')});
},true);
""", injectionTime: .atDocumentStart, forMainFrameOnly: true)

extension Viewer {
    var learningFolder: URL {
        if let learningStorageOverride { return learningStorageOverride }
        return FileManager.default.urls(for:.applicationSupportDirectory,in:.userDomainMask)[0]
            .appendingPathComponent(Bundle.main.bundleIdentifier ?? "com.statsdirect.viewer.prototype").appendingPathComponent("Learning")
    }
    var learningDiagnostics: [String:Any] {
        let runtime = (try? JSONSerialization.jsonObject(with:Data(contentsOf:root.appendingPathComponent("Tutor/runtime.json")))) as? [String:Any]
        return ["appVersion":Bundle.main.object(forInfoDictionaryKey:"CFBundleShortVersionString") as? String ?? "development", "engineVersion":engineVersion,"engineRevision":engineRevision,"tutorRuntime":runtime?["version"] ?? "unknown","promptVersion":"statsdirect-chatgpt-tutor-v4","libraryVersion":learningLessons.compactMap{$0["contentVersion"] as? String}.max() ?? "unknown"]
    }
    var learningLessons: [[String: Any]] {
        (try? JSONSerialization.jsonObject(with:Data(contentsOf:root.appendingPathComponent("Learn/lessons.json")))) as? [[String:Any]] ?? []
    }
    @objc func openLearning() {
        if let existing = documents.first(where:{$0.kind == "learn"}) { recoverLearningRenderer(existing); tabs.selectTabViewItem(existing.item); return }
        newDocument(kind:"learn",title:"Learning",url:root.appendingPathComponent("Learn/index.html"))
    }
    @objc func openLearningOptions() {
        if let existing = documents.first(where:{$0.kind == "learn"}) {
            recoverLearningRenderer(existing); tabs.selectTabViewItem(existing.item)
            if existing.learningRendererReady { learningScript(existing,"showOptions",NSNull()) }
            else { existing.initialLearningView = "options" }; return
        }
        let doc = newDocument(kind:"learn",title:"Learning",url:root.appendingPathComponent("Learn/index.html")); doc.initialLearningView = "options"
    }
    /// `submitted`: the event answers the question being asked now, refused before it became a request (the tutor turned off, a
    /// changed account, practice under way), so it reaches the page and recovery whatever ended before it.
    func learningScript(_ doc: Document, _ action: String, _ value: Any, submitted: Bool = false) {
        guard documents.contains(where:{$0 === doc}) else { return }
        if ["partial","reply","tutorError"].contains(action), let payload = value as? [String:Any], let id = payload["id"] as? String {
            // Reliability audit C2 (Codex's retest): a reply's end is final. A fragment, reply or Stop for a request that has ended,
            // one queued before a workbook switch say, or for a request a newer question replaced, reaches neither the page nor
            // recovery.
            let retained = doc.learningReplyEvent, retainedID = (retained?["value"] as? [String:Any])?["id"] as? String
            if !submitted {
                if id == retainedID, ["reply","tutorError"].contains(retained?["action"] as? String ?? "") { return }
                guard id == doc.learningRequestID || id == retainedID else { return }
            }
            // The text kept for recovery is this question's own: another question's partial reply is not carried to it.
            let partial = action == "partial" ? payload["text"] as? String ?? "" : id == retainedID ? retained?["partial"] as? String ?? "" : ""
            doc.learningReplyEvent = ["action":action,"value":payload,"partial":partial]
        }
        guard doc.learningRendererReady, !doc.learningNeedsRecovery,
              let data = try? JSONSerialization.checkedData(withJSONObject:value,options:[.fragmentsAllowed]) else { return }
        // A callback the page does not have is passed by.
        doc.web.evaluateJavaScript("window.statsDirectLearn?.\(action)?.(\(String(decoding:data,as:UTF8.self)))")
    }
    /// The connection as the Learning page shows it (host contract 2, HOST-CONTRACT.md "Connection"), as Windows sends it
    /// (LearningConnection.Settings): the account and the recipient only while questions can be sent. The Mac has no
    /// Windows administrator levels. Snapshot providers explain the selected-range rule here.
    func learningSettings(_ doc: Document) {
        let snapshot = aiService.snapshot(), provider = snapshot.provider.name, connected = snapshot.state == .connected
        func json(_ text: String?) -> Any { if let text { return text }; return NSNull() }
        let label: String = switch snapshot.state {
            case .connected: "Connected to \(provider)"
            case .restoring: "Connecting to \(provider)…"
            case .signingIn: "Finish signing in to \(provider) in your browser"
            case .setup: "\(provider) needs setting up"
            case .disabled: AIConnectionText.disabled
            case .signedOut, .offline: aiService.status
        }
        let account: Any = connected ? ["display": json(snapshot.account), "workspace": json(snapshot.workspace)] as [String: Any] : NSNull()
        var settings: [String: Any] = ["state": snapshot.state.rawValue, "provider": ["id": snapshot.provider.id, "name": provider],
                                       "account": account, "recipient": connected ? json(snapshot.recipient) : NSNull(), "label": label]
        if aiService.policy.locked { settings["providerManaged"] = true }
        learningScript(doc,"settings",settings)
    }
    func handleLearning(_ message: WKScriptMessage) {
        guard message.name == "statsDirectLearn", message.frameInfo.isMainFrame,
              let web = message.webView, let doc = document(for:web), doc.kind == "learn", !doc.learningNeedsRecovery,
              web.url?.standardizedFileURL == root.appendingPathComponent("Learn/index.html").standardizedFileURL,
              let body = message.body as? [String:Any], let action = body["action"] as? String else { return }
        switch action {
        case "ready":
            guard !doc.learningRendererReady else { return }
            // The page declares the host contract it was built for (Learn/HOST-CONTRACT.md); a page built for another number is refused before any state reaches it.
            guard let contract = body["hostContract"] as? Int, contract == LearningHostContract.version else {
                doc.learningRendererReady = true
                let declared = (body["hostContract"] as? Int).map(String.init) ?? "none"
                learningScript(doc,"loadError","This Learning page declares host contract \(declared), but this StatsDirect implements contract \(LearningHostContract.version). Update StatsDirect or the Learning package.")
                return
            }
            doc.learningRendererReady = true
            doc.learningBridgeGeneration = UUID().uuidString
            learningScript(doc,"bridgeGeneration",doc.learningBridgeGeneration)
            do {
                let url = learningFolder.appendingPathComponent("portfolio.json")
                if let state = doc.learningState { learningScript(doc,"restore",state) }
                else if FileManager.default.fileExists(atPath:url.path) {
                    let data = try Data(contentsOf:url)
                    guard data.count <= LearningRecordFile.maximumBytes else { throw LearningTutor.Failure(message:"The saved learning record is too large to open. Export a copy from the Learning folder.") }
                    let saved = try JSONSerialization.jsonObject(with:data)
                    doc.learningRContexts = (saved as? [String:Any])?["rContexts"] as? [String:[String:String]] ?? [:]
                    doc.learningFileVersion = .digest(Self.learningDigest(data)); doc.learningConflictCopy = nil
                    learningScript(doc,"restore",saved)
                } else { doc.learningFileVersion = .absent; doc.learningConflictCopy = nil; learningScript(doc,"restore",NSNull()) }
                learningSettings(doc)
                learningScript(doc,"diagnostics",learningDiagnostics)
                refreshLearningWorkspace(doc)
                Task { @MainActor in
                    do { if !TutorPolicy.disabled { try await self.aiService.refreshAccount() } }
                    catch { self.learningScript(doc,"notice",error.localizedDescription) }
                }
                coursePackInfo(doc)
                if let event = doc.learningReplyEvent { learningScript(doc,"resumeReply",event) }
                if doc.initialLearningView == "options" { doc.initialLearningView = nil; learningScript(doc,"showOptions",NSNull()) }
            } catch { learningScript(doc,"loadError",error.localizedDescription) }
        case "answerMenu":
            (web as? ReportWebView)?.overAnswer = body["answer"] as? Bool == true
        case "save":
            // Host contract 3: the save's revision comes back unchanged, as an integer, in saved or, when the record is not saved,
            // in saveFailed, which says whether this window's record was saved separately and why it was not saved.
            let revision = NSNumber(value:(body["revision"] as? NSNumber)?.int64Value ?? 0)
            // The reason travels in saveFailed's message, with no separate notice, so that an earlier save's reason never follows a
            // newer save's success (host contract 3, learning-v3.0.0; as Windows 4f303b25).
            func saveFailed(copy: Bool, _ message: String) {
                learningScript(doc,"saveFailed",["revision":revision,"copy":copy,"message":message])
            }
            guard let state = body["state"] as? [String:Any], state["schemaVersion"] as? Int == 2, LearningRecordFile.fits(state) else {
                saveFailed(copy:false,"The learning record could not be saved. Export it before closing."); return
            }
            do {
                try persistLearningState(doc,state)
                if let event = doc.learningReplyEvent, event["action"] as? String != "partial",
                   let id = (event["value"] as? [String:Any])?["id"] as? String,
                   (state["conversation"] as? [[String:Any]])?.contains(where:{$0["id"] as? String == id}) == true || (state["diagnostics"] as? [String:Any])?["requestID"] as? String == id {
                    doc.learningReplyEvent = nil
                }
                learningScript(doc,"saved",revision)
            } catch let conflict as LearningSaveConflict {
                saveFailed(copy:conflict.copy != nil,conflict.localizedDescription)
            } catch {
                saveFailed(copy:false,"Learning record was not saved: " + error.localizedDescription)
            }
        case "importCoursePack": importCoursePack(doc)
        case "exampleCourse": useExampleCourse(doc)
        case "importProviderReview": importProviderReview(doc)
        case "captureLearningEvidence": captureLearningEvidence(doc,documentID:body["documentID"] as? String ?? "")
        case "workspace":
            guard doc.learningTask == nil else { return }
            if let choice = body["choice"] as? String, choice.isEmpty || choice == "__none__" || documents.contains(where:{$0.id == choice && $0.kind != "learn" && !$0.isLocalTool}) { doc.learningSourceID = TutorPolicy.disabled ? "__none__" : choice }
            if let data=documents.first(where:{$0.id==doc.learningSourceID && $0.kind=="grid"}) { selectAIDataDocument(data.id) }
            refreshLearningWorkspace(doc)
        case "aiOptions": configureLearningAI(doc,retry:body["retry"] as? Bool == true)
        case "ask": askLearningTutor(doc,body)
        case "cancel":
            // Stop is for the question being answered, named by its id; with no question running there is nothing to stop.
            guard let id = body["id"] as? String, id == doc.learningRequestID else { return }
            doc.learningTask?.cancel(); doc.learningTask = nil; doc.learningRequestID = nil
            chatGPTTutor.diagnostic = nil; aiService.cancelReply()
            learningScript(doc,"tutorError",["id":id,"message":"Reply stopped. You can send another question."])
        case "help":
            if let id = body["lesson"] as? String, let lesson = (learningLessons + providerLessons).first(where:{$0["id"] as? String == id}), let help = lesson["help"] as? String, !help.isEmpty {
                openHelp(root.appendingPathComponent("Help/" + help),title:lesson["title"] as? String ?? "Learning")
            }
        case "example", "r":
            if let id = body["lesson"] as? String, let lesson = (learningLessons + providerLessons).first(where:{$0["id"] as? String == id}) { openLearningExample(lesson,inR:action == "r") }
        case "copyCode":
            // The shared page counts 100,000 UTF-16 units (host contract 2); the host must not refuse less.
            if let code=body["code"] as? String, code.utf16.count<=100_000 { NSPasteboard.general.clearContents(); NSPasteboard.general.setString(code,forType:.string) }
        case "openRCode":
            guard body["generation"] as? String == doc.learningBridgeGeneration,
                  let messageID=body["messageID"] as? String, let blockIndex=body["blockIndex"] as? Int,
                  let lessonID=body["lessonID"] as? String, lessonID == doc.learningState?["lesson"] as? String else { return }
            do {
                // The page's own text for the clicked block (learning-v1.1.6) and for the R blocks before it (learning-v1.1.13).
                // A page that sends no text goes by position, as before; one that sends no `before`, by position and text.
                // A `before` that is not a list of strings, or a `code` that is not a string, matches no block.
                let before=body["before"] as? [String]
                guard body["before"] == nil || before != nil, body["code"] == nil || body["code"] is String else {
                    throw ConversationRScript.Failure(message:ConversationRScript.unmatchedNotice)
                }
                let code=try learningRScript(doc,messageID:messageID,lessonID:lessonID,blockIndex:blockIndex,shown:body["code"] as? String,before:before)
                let example=makeRScript(script:code,title:"Tutor example",saved:false,prepareAIScriptPackages:doc.learningRContexts[messageID] != nil)
                // An assistant's code: running it is work of the user's own (the R session's close question, as on Windows).
                example.rConsolePane?.aiWrittenScript=true
                status.stringValue="Review the source, earlier examples and suggested R code before choosing Run"
            } catch { learningScript(doc,"notice",error.localizedDescription) }
        case "export": exportLearningRecord(doc,body:body,email:false)
        case "email": exportLearningRecord(doc,body:body,email:true)
        default: learningScript(doc,"notice","StatsDirect does not understand the Learning page's request \"\(action)\". The Learning package and this StatsDirect may be out of step.")
        }
    }
    static let replyStillArriving = "This reply is still arriving. Wait until it is complete, then open its code in R."
    func learningRScript(_ doc: Document,messageID: String,lessonID: String,blockIndex: Int,shown: String? = nil,before: [String]? = nil) throws -> String {
        let rows=(doc.learningState?["conversation"] as? [[String:Any]] ?? []).filter{$0["lessonId"] as? String == lessonID || ($0["lessonId"] == nil && lessonID == "epidemiology")}
        let messages: [[String:String]]=rows.map { row in
            var result=["id":row["id"] as? String ?? "","role":row["role"] as? String ?? "","text":row["text"] as? String ?? ""]
            result["recipient"] = row["recipient"] as? String
            if result["role"] == "assistant", row["source"] as? String == "Study guide" { result["lessonPrompt"] = "true" }
            if let context=doc.learningRContexts.values.first(where:{$0["userMessageID"]==result["id"]}) { result["rSource"]=context["rSource"] }
            if let context=doc.learningRContexts[result["id"] ?? ""] { result["rData"]=context["rData"] }
            return result
        }
        guard let index=messages.firstIndex(where:{$0["id"]==messageID}) else {
            // The shared page leaves Open in R on a reply that is still arriving, which is not in the record yet. Windows'
            // host answers with the same sentence.
            if doc.learningTask != nil, doc.learningRequestID == messageID { throw ConversationRScript.Failure(message:Self.replyStillArriving) }
            throw ConversationRScript.Failure(message:"That conversation has changed. Select its R code again.")
        }
        var block=blockIndex
        if let shown {
            block=ConversationRScript.findBlock(ConversationRScript.readBlocks(messages[index]["text"] ?? ""),position:blockIndex,shown:shown,before:before)
            guard block>=0 else { throw ConversationRScript.Failure(message:ConversationRScript.unmatchedNotice) }
        }
        return try ConversationRScript.build(messages,messageIndex:index,blockIndex:block)
    }
    /// Host contract 2 (aiOptions), as on Windows (LearningService "aiOptions"): Retry checks the saved sign-in again at once
    /// and opens AI Options only if that does not end connected; otherwise AI Options opens, under the organisation's policy
    /// too, where it shows the restriction. Neither sends the question waiting in the page.
    func configureLearningAI(_ doc: Document, retry: Bool = false) {
        if retry, !TutorPolicy.disabled { aiOptions.connect(.check, showUnlessConnected: true) } else { learningSettings(doc); openAIOptions() }
    }
    func askLearningTutor(_ doc: Document, _ body: [String:Any]) {
        guard doc.learningTask == nil, let id = body["id"] as? String else { return }
        func failure(_ message: String) { learningScript(doc,"tutorError",["id":id,"message":message],submitted:true) }
        if let quiz = doc.learningState?["quiz"] as? [String:Any], quiz["mode"] as? String == "test", quiz["completedAt"] is NSNull { failure("Finish or end the independent practice before asking the tutor."); return }
        guard !TutorPolicy.disabled else { failure(TutorPolicy.message); learningSettings(doc); return }
        // Host contract 2: the question goes only to the account the page showed when it was asked, and the tutor checks that
        // again just before sending. Otherwise nothing is sent and the page puts the question back in its box.
        guard let recipient = body["recipient"] as? String, aiService.snapshot().state == .connected, aiService.recipient == recipient else {
            learningSettings(doc)
            learningScript(doc,"tutorError",["id":id,"message":AIConnectionText.destinationChanged(aiService.snapshot(),sent:false),
                                             "reason":"recipientChanged","sent":false],submitted:true)
            return
        }
        guard let lessonID = body["lesson"] as? String, let lesson = (learningLessons + providerLessons).first(where:{$0["id"] as? String == lessonID}),
              let messages = body["messages"] as? [[String:String]], let profile = body["profile"] as? String, let stage = body["stage"] as? String else { return }
        var context = "Learner pathway: \(profile.prefix(100)). R experience: \(stage.prefix(100)).\n"
        // Include the complete bundled R examples, including the score-interval helper.
        // The overall lesson/profile budget below stays unchanged.
        for field in ["title","objective","summary","challenge","steps","r"] { context += "\(field): \((lesson[field] as? String ?? "").prefix(field == "title" ? 200 : field == "r" ? 4000 : 1500))\n" }
        if let question = body["practiceContext"] as? String { context += "Practice discussion: \(question.prefix(6000))\n" }
        if let goals = body["learningGoals"] as? [String:Any] {
            for field in ["statisticalSkills","needs","qualifications","priorKnowledge","targetDate","style"] { if let text = goals[field] as? String { context += "Learner \(field): \(text.prefix(1000))\n" } }
            if let focus = goals["focus"] as? [String] { context += "Learning priorities: " + focus.prefix(10).joined(separator:", ") + "\n" }
        }
        if let training = doc.learningState?["training"] as? [String:Any] {
            for key in ["providerName","courseTitle","courseVersion","requirements","cpdStatement"] {
                if let value = training[key] as? String { context += "Course \(key): \(value.prefix(500))\n" }
            }
            switch training["assessmentType"] as? String ?? "none" {
            case "cpd": context += "Assessment preference: continued professional development credits. Help build evidence and reflection for the provider's review; the provider decides any credit.\n"
            case "self": context += "Assessment preference: AI supported self-assessment. Offer formative questions, wait for the learner's reasoning, then give feedback and a next learning step.\n"
            default: context += "Assessment preference: none. Focus on teaching and the learner's goals; introduce assessment only if the learner requests it.\n"
            }
        }
        let skills = (body["learningGoals"] as? [String:Any])?["statisticalSkills"] as? String ?? "beginner"
        context += "\nCURRENT TEACHING LEVEL (supersedes the style of older replies): " + skills + ". "
        if skills == "advanced" { context += "Assume statistical foundations. Discuss estimands, assumptions, relevant equations and limitations; avoid repeating elementary definitions unless asked. " }
        else if skills == "intermediate" { context += "Build on basic interpretation; explain method choice, assumptions and diagnostics. " }
        else { context += "Start with plain-language interpretation and introduce one new idea at a time. " }
        if stage == "Practise R coding" { context += "For analysis questions include a concise executable R example tied to the actual supplied/read data, with relevant diagnostics. Do not invent worksheet values. " }
        else if stage == "Connect menus to R" { context += "Connect each StatsDirect menu action to its equivalent R command and explain the arguments. " }
        context += "For the current question use these settings even when older replies were written for a beginner.\n"
        var courseSources: [[String:String]] = []
        // Reserve space for complete curated material, workspace metadata and the method catalogue.
        if context.count > 8000 { context = String(context.prefix(7900)) + "\n[Course/lesson context is a bounded excerpt.]\n" }
        // The whole reference context is cut at 32,000 characters. The curated lesson gets what the text above, the workspace
        // summary (6,000 at most), the method catalogue and the section headings leave, so nothing after it is cut short.
        // Course excerpts then take what is left under the same sum.
        let methods = analysisCatalog.keys.sorted().map { $0 + ": " + (analysisCatalog[$0]?["title"] as? String ?? $0) }.joined(separator:"\n")
        if let curated = LearningLibrary.context(for:lesson,limit:LearningLibrary.limit(learnerText:context.count,catalogue:methods.count)) {
            context += curated
            courseSources.append(LearningLibrary.source(for:lesson))
        }
        var materials: [CoursePack.Material] = []
        if let pack = loadCoursePack() {
            materials += pack.documents
        }
        // Web-resource selection is retired from the learner form. Preserve old caches on disk,
        // but use the shipped lessons and explicit tutor pack rather than hidden cached sources.
        if !materials.isEmpty {
            let reference = CoursePack(schemaVersion:1,title:"Tutor course pack",documents:materials)
            let excerpts = reference.excerpts(for:(messages.last?["text"] ?? "") + " " + (lesson["topic"] as? String ?? ""))
            context += "\nRETRIEVED COURSE/WEB EXCERPTS (only these extracts have been read; cite source IDs, URLs and page titles):\n"
            for excerpt in excerpts {
                let block = "[Course: \(excerpt.id)] \(excerpt.title)\nURL: \(excerpt.url ?? "local course pack")\nRetrieved: \(excerpt.retrievedAt ?? "local import")\n\(excerpt.text)\n\n"
                guard context.count + block.count <= LearningLibrary.learningContextLimit(catalogue:methods.count) else { break }
                context += block
                courseSources.append(["id":excerpt.id,"title":excerpt.title,"url":excerpt.url ?? "","retrievedAt":excerpt.retrievedAt ?? ""])
            }
        }
        // The page sends only what was said with this account since the last change of account (host contract 2).
        doc.learningRequestID = id
        doc.learningReplyEvent = ["action":"partial","value":["id":id,"text":""],"partial":""]
        doc.learningTask = Task { @MainActor [weak self, weak doc] in
            // Reliability audit C2 (Codex's third retest): a question stopped, or whose workbook changed, before this task first ran has
            // ended already. Its task returns before setting the provider's diagnostic handler, which a newer question may own.
            guard let self, let doc, !Task.isCancelled, doc.learningRequestID == id else { return }
            var diagnostics: [String] = []
            self.chatGPTTutor.diagnostic = { event in if diagnostics.count < 120 { diagnostics.append(event) } }
            defer { if doc.learningRequestID == id { self.chatGPTTutor.diagnostic = nil; doc.learningTask = nil; doc.learningRequestID = nil; self.refreshLearningWorkspace(doc) } }
            do {
                let workspace = LearningWorkspace(self,doc,id)
                try await workspace.authorize()
                @MainActor func keepRContext() {
                    doc.learningRContexts[id] = ["userMessageID":body["userMessageID"] as? String ?? "","rSource":workspace.rSource,"rData":workspace.rData]
                    if let state=doc.learningState { try? self.persistLearningState(doc,state) }
                }
                // Snapshot providers capture only what this request delivers.
                // The interactive tutor can request additional documents later.
                if aiService.isChatGPT { keepRContext() }
                var approved = !aiService.isChatGPT ? try await workspace.approvedSnapshot() : nil
                // Microsoft Copilot's questions about one lesson continue one conversation while no document is shared with
                // it (Windows 5.4.13). The transport still checks the whole lesson context and every earlier turn.
                let lessonOnly = aiService.provider == .copilot && workspace.allowed.isEmpty && !lessonID.isEmpty
                    && approved?.records.isEmpty == true
                let history = workspace.sharedHistory(messages,lesson:lessonID,userMessageID:body["userMessageID"] as? String ?? "",
                                                      copilotChallenge:lessonOnly ? lesson["challenge"] as? String ?? "" : nil)
                if lessonOnly, workspace.lessonHistoryWhole {
                    let sharing = aiSharing.revision, shared = aiSharing.historyRevision
                    if let held = doc.learningCopilotScopes[lessonID], held.sharing == sharing, held.history == shared {
                        approved?.conversationKey = held.key
                    } else {
                        let key = UUID()
                        doc.learningCopilotScopes[lessonID] = (key, sharing, shared)
                        approved?.conversationKey = key
                    }
                } else { doc.learningCopilotScopes[lessonID] = nil }
                let overview = approved == nil ? try await workspace.overview() : [:]
                let metadata = String(decoding:try JSONSerialization.data(withJSONObject:overview,options:[.sortedKeys]),as:UTF8.self)
                let tools = TutorTools.definitions.filter { !workspace.allowed.isEmpty || ["statsdirect_method_help","statsdirect_workspace"].contains($0["name"] as? String ?? "") }
                try workspace.check()
                // While nothing comes from Google the page says so in place of its own words, until the first sign of an answer
                // (Windows 5.4.23).
                var quiet = false
                let show: @MainActor (GeminiActivity) -> Void = { [weak self,weak doc] now in
                    guard quiet || now == .quiet else { return }
                    quiet = now == .quiet
                    guard let self,let doc,doc.learningRequestID==id else { return }
                    self.learningScript(doc,"toolActivity",["id":id,"text":quiet ? now.words : "The tutor is thinking…"])
                }
                let result = try await self.aiService.converse(context:"COURSE, LESSON AND LEARNING CONTEXT (separate from open data):\n" + context + "\nCURRENT STATSDIRECT WORKSPACE (metadata, not cell values):\n" + String(metadata.prefix(LearningLibrary.workspaceLimit)) + "\nMETHOD CATALOGUE:\n" + methods,messages:history,tools:tools,progress:{ [weak self,weak doc] text in
                    show(.thinking)
                    guard let self,let doc,doc.learningRequestID==id else { return }
                    self.learningScript(doc,"partial",["id":id,"text":text])
                },toolHandler:{ name, arguments in
                    let value = try await workspace.call(name,arguments)
                    keepRContext(); return value
                },recipient:recipient,providerContext:approved,questionSent:{ [weak self,weak doc] in
                    // An approved workbook whose cells could not go with the question is said as the question goes (Windows 5.4.13).
                    guard let self,let doc,doc.learningRequestID==id,let omitted=workspace.snapshotNotice else { return }
                    self.learningScript(doc,"notice",omitted)
                },geminiActivity:show)
                if approved != nil { keepRContext() }
                try Task.checkCancellation()
                guard doc.learningRequestID == id else { return }
                self.learningScript(doc,"reply",["id":id,"recipient":recipient,"text":result.text,"model":result.model,"responseID":result.responseID,"promptVersion":result.promptVersion,"courseSources":self.aiService.provider == .gemini ? [] : courseSources,"workspaceSources":workspace.sources,"diagnostics":diagnostics])
                // The early line about the allowance, once for each window, is a notice on the page when it is due.
                // That, or a workbook whose cells could not go, is said again where the reply ends, the cells first.
                let allowance = self.aiService.takeAllowanceWarning(for:recipient)
                if let omitted = workspace.snapshotNotice { self.learningScript(doc,"notice",allowance.map { omitted + " " + $0 } ?? omitted) }
                else if let allowance { self.learningScript(doc,"notice",allowance) }
            } catch {
                if !Task.isCancelled, doc.learningRequestID == id {
                    var stopped: [String:Any] = ["id":id,"diagnostics":diagnostics]
                    if let changed = error as? AIRecipientChanged {
                        // Host contract 2: the page has the new settings first, then the reason, and puts the question back in its box.
                        // Signing out stops the reply while the account is still set, so its own words are used: compared then, the
                        // recipient read as the same account signing in again (Claude's retest, 12 December 2026).
                        let again = changed.sent && !changed.signedOut && self.aiService.recipient == recipient
                        stopped["message"] = again ? AIConnectionText.signedInAgain(self.aiService.provider)
                            : changed.signedOut ? changed.message
                            : AIConnectionText.destinationChanged(self.aiService.snapshot(),sent:changed.sent)
                        stopped["reason"] = "recipientChanged"; stopped["sent"] = changed.sent
                        self.learningSettings(doc)
                    } else {
                        stopped["message"] = error is URLError ? self.aiService.provider.name + " could not be reached. Check your network and try again." : error.localizedDescription
                    }
                    self.learningScript(doc,"tutorError",stopped)
                }
            }
        }
    }
    /// Reliability audit C2: a reply the host stops because the shared workbook changed ends on the page as Stop ends it, with one
    /// terminal event that is kept for recovery; Windows sends the same tutor error (LearningQuestions.cs).
    func stopLearningReply(_ doc: Document) {
        guard let task = doc.learningTask else { return }
        task.cancel()
        guard let id = doc.learningRequestID else { return }
        // As Stop ends a reply: the request ends now, not when its task unwinds, so the provider is stopped, the workspace reads no
        // more for it, and a fragment or Stop for it still queued changes nothing (Codex's retest).
        doc.learningTask = nil; doc.learningRequestID = nil
        chatGPTTutor.diagnostic = nil; aiService.cancelReply()
        learningScript(doc,"tutorError",["id":id,"message":"Reply stopped. No further document content will be shared. Your question is kept in the learning record."])
    }
    func captureLearningEvidence(_ doc: Document, documentID: String) {
        guard doc.learningTask == nil, let source = documents.first(where:{$0.id == documentID}), ["report","r"].contains(source.kind) else {
            learningScript(doc,"notice","Choose an open report or R session to attach."); return
        }
        Task { @MainActor in
            do {
                let text: String
                if let pane = source.rConsolePane {
                    text = "R SCRIPT\n" + pane.sourceText + "\nR OUTPUT\n" + pane.outputText
                } else if let pane = source.rPane {
                    text = "R SCRIPT\n" + pane.editor.string + "\nR OUTPUT\n" + pane.console.string
                } else {
                    let value = try await self.learningJavaScript(source,"({text:document.body.innerText})")
                    text = value["text"] as? String ?? ""
                }
                guard self.documents.contains(where:{$0 === source}), text.utf8.count <= 200_000 else { throw LearningTutor.Failure(message:"This document is too large to attach as a text snapshot, or has closed. Export it separately.") }
                self.learningScript(doc,"evidence",["title":source.title,"at":ISO8601DateFormatter().string(from:Date()),"text":text])
            } catch { self.learningScript(doc,"notice",error.localizedDescription) }
        }
    }

    func openLearningExample(_ lesson: [String:Any], inR: Bool) {
        let title = lesson["title"] as? String ?? "Learning example"
        if inR, let script = lesson["r"] as? String {
            let providerCourse = lesson["providerCourse"] as? Bool == true
            if InteractiveRConsole.enabled {
                makeRConsole(script: script, title: title, saved: true, autoRun: !providerCourse, startInScript: providerCourse)
            } else {
                let doc = makeRScript(script: script, title: title, saved: true)
                if !providerCourse { doc.rPane?.runScript() }
            }
            return
        }
        guard let operation = lesson["operation"] as? String, let definition = analysisCatalog[operation] else { return }
        var source: [String:Any]?
        if let columns = lesson["columns"] as? [[String:Any]], !columns.isEmpty {
            var cells: [[String:Any]] = []; var rows = 0
            for (col,column) in columns.enumerated() {
                cells.append(["col":col,"row":0,"text":column["title"] as? String ?? "Variable","kind":"text"])
                let values = column["values"] as? [NSNumber] ?? []; rows = max(rows,values.count)
                for (row,value) in values.enumerated() { cells.append(["col":col,"row":row+1,"text":value.stringValue,"kind":"number"]) }
            }
            let grid = newDocument(kind:"grid",title:"Example · " + title,url:root.appendingPathComponent("Grid/index.html"))
            grid.workbookName = title + ".xlsx"
            grid.pendingWorkbook = ["name":grid.workbookName,"formulaCount":0,"sheets":[["name":"Fictional data","rows":max(100,rows+1),"columns":max(8,columns.count),"headerRow":true,"cells":cells]]]
            source = ["name":title + " / Fictional data","columns":columns.map{$0["title"] as? String ?? "Variable"},"cells":cells,"firstRow":2,"rows":rows+1,"selection":Array(0..<columns.count),"range":["first":2,"last":rows+1],"formulasStale":false]
        }
        let doc = newDocument(kind:"operation",title:nextAnalysisTitle(definition["title"] as? String ?? title),url:root.appendingPathComponent("Grid/operation.html"))
        doc.operationName = operation; doc.initialOperationSource = source
    }
    func exportLearningRecord(_ doc: Document, body: [String:Any], email: Bool) {
        guard let text = body["text"] as? String, let record = body["record"] as? [String:Any] else { return }
        // The limit is the saved record's, on the same compact form (as Windows applies it): what can be saved can be
        // exported. The exported copy itself is indented for reading.
        guard text.utf8.count <= LearningRecordFile.maximumBytes, LearningRecordFile.fits(record),
              let json = try? JSONSerialization.data(withJSONObject:record,options:[.prettyPrinted,.sortedKeys]) else {
            learningScript(doc,"notice","The learning record is too large to export."); return
        }
        let filename = "StatsDirect-learning-" + ISO8601DateFormatter().string(from:Date()).replacingOccurrences(of:":",with:"-")
        if email {
            guard let recipient = body["recipient"] as? String, LearningLinks.email(recipient) else { learningScript(doc,"notice","Enter a single valid review email address."); return }
            do {
                let folder = learningFolder.appendingPathComponent("Review drafts").appendingPathComponent(UUID().uuidString)
                try FileManager.default.createDirectory(at:folder,withIntermediateDirectories:true,attributes:[.posixPermissions:0o700])
                let attachment = folder.appendingPathComponent(filename + ".txt")
                let structured = folder.appendingPathComponent(filename + ".json")
                try Data(text.utf8).write(to:attachment,options:.atomic)
                try json.write(to:structured,options:.atomic)
                try FileManager.default.setAttributes([.posixPermissions:0o600],ofItemAtPath:attachment.path)
                try FileManager.default.setAttributes([.posixPermissions:0o600],ofItemAtPath:structured.path)
                guard let service = NSSharingService(named:.composeEmail), service.canPerform(withItems:[attachment]) else {
                    NSWorkspace.shared.activateFileViewerSelecting([attachment])
                    learningScript(doc,"notice","Mail is not configured. The review record is ready in Finder; attach it to your own email to " + recipient + "."); return
                }
                service.recipients = [recipient]; service.subject = "StatsDirect learning record — external review request"
                service.perform(withItems:["Please review my attached StatsDirect learning record, including practice answers, practical submissions and the teaching conversation, and advise whether it meets your assessment or CPD requirements. TXT and JSON versions contain the same record. The provisional score has not been independently verified by the provider.",attachment,structured])
                learningScript(doc,"notice","Email draft opened with the complete learning record attached. Review it and send it in Mail. StatsDirect cannot confirm delivery or accreditation.")
            } catch { learningScript(doc,"notice","Could not prepare the email attachment: " + error.localizedDescription) }
        } else {
            let format=body["format"] as? String ?? "txt"
            guard ["txt","json","html","pdf","docx"].contains(format) else { return }
            let panel = NSSavePanel(); panel.allowedContentTypes = [UTType(filenameExtension:format)!]; panel.nameFieldStringValue = filename + "." + format
            panel.beginSheetModal(for:window) { response in
                guard response == .OK, let url = panel.url else { return }
                let chosen = ChosenName(url)   // what the export may replace, as its name is chosen (Windows 5.4.8)
                Task { @MainActor in
                    do {
                        let data: Data
                        if format == "json" { data=json }
                        else if format == "txt" { data=Data(text.utf8) }
                        else {
                            guard let html=body["html"] as? String,html.utf8.count<=15_000_000 else { throw LearningTutor.Failure(message:"The formatted record is too large to export.") }
                            data=try await self.learningRecordData(html,format:ReportFormat(rawValue:format)!)
                        }
                        try FileReplacement.write(data, to: url, chosen: chosen)
                        self.learningScript(doc,"notice","Learning record exported to " + url.lastPathComponent)
                        self.status.stringValue = "Exported " + url.lastPathComponent   // replaces the reason an earlier save failed
                    } catch { self.showError(error.localizedDescription) }
                }
            }
        }
    }
}
