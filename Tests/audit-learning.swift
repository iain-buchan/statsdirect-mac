import Cocoa
import WebKit

// Exercise the shipped Learning page and the real grid through the native host.
// Only the three in-process / local synthetic provider fixtures can answer here.
@MainActor enum LearningAuditConnection {
    case copilot(FixtureHTTP)
    case claude(ClaudeTestTransport)
    case gemini(@MainActor () -> [String])

    var count: Int {
        switch self {
        case .copilot(let mock): mock.chats.count
        case .claude(let http): http.messages.count
        case .gemini(let prompts): prompts().count
        }
    }

    func answer(_ marker: String) -> String {
        switch self {
        case .copilot(let mock): mock.nextAnswer = marker
        case .claude(let http): http.response = marker
        case .gemini: return "Synthetic Gemini reply."
        }
        return marker
    }

    func capture(_ question: String) throws -> (String, [String:Any]) {
        switch self {
        case .copilot(let mock): return (mock.latest, mock.latestJSON)
        case .claude(let http):
            guard let body = http.requests.last?.httpBody else { throw ClaudeFailure.incomplete }
            return (String(decoding:body,as:UTF8.self), http.json)
        case .gemini(let prompts):
            guard let prompt = prompts().last else { throw CopilotFailure.invalidReply }
            if prompt == question { return (prompt, [:]) }
            guard let line = prompt.split(separator:"\n").last,
                  let json = try JSONSerialization.jsonObject(with:Data(line.utf8)) as? [String:Any] else {
                throw CopilotFailure.invalidReply
            }
            return (prompt, json)
        }
    }
}

extension CopilotChecks {
    /// Called immediately after the approved A2:A4 setup of the Copilot integration driver.
    static func auditLearning(_ v: Viewer, mock: FixtureHTTP, book: Document) async throws {
        guard v.aiService.provider == .copilot else { throw CopilotFailure.changed }
        v.openLearning()
        guard let doc = v.documents.first(where: { $0.kind == "learn" }) else { throw CopilotFailure.changed }
        try await auditLesson(v, doc, book, .copilot(mock))
    }

    static func auditClaudeLearning(_ v: Viewer, transport: ClaudeTestTransport, learning: Document) async throws {
        guard v.aiService.provider == .claude else { throw CopilotFailure.changed }
        let previous = transport.response
        defer { transport.response = previous }
        try await auditLessonOnNewSheet(v, learning, .claude(transport))
    }

    static func auditGeminiLearning(_ v: Viewer, recorded: @escaping @MainActor () -> [String], learning: Document) async throws {
        guard v.aiService.provider == .gemini else { throw CopilotFailure.changed }
        try await auditLessonOnNewSheet(v, learning, .gemini(recorded))
    }

    private static func auditLessonOnNewSheet(_ v: Viewer, _ doc: Document, _ connection: LearningAuditConnection) async throws {
        let book = v.newDocument(kind:"grid",title:"QZ_LEARN_SYNTHETIC",url:v.root.appendingPathComponent("Grid/index.html"))
        defer { v.remove(book) }
        try await wait("Learning audit grid") { book.gridPageReady && !book.web.isLoading && book.aiWorksheet != nil }
        _ = try await book.web.callAsyncJavaScript("""
            const grid = window.statsDirectGrid;
            await grid.loadWorkbook({name:'Synthetic',sheets:[{name:'Ages',rows:100,columns:8,headerRow:false,
              cells:['QZAGE','26','53','68','unselected_QZ'].map((text,row) =>
                ({col:0,row,text,kind:row===0 || row===4 ? 'text' : 'number'}))}]});
            grid.selectCells({x:0,y:1,width:1,height:3});
            return true
            """,arguments:[:],in:nil,contentWorld:.page)
        try await wait("Learning audit synthetic range") {
            book.aiWorksheet?.sheetName == "Ages" && book.aiWorksheet?.label == "A2:A4" && book.aiWorksheet?.hasData == true
        }
        v.tabs.selectTabViewItem(doc.item)
        try await auditLesson(v, doc, book, connection)
    }

    private static func auditLesson(_ v: Viewer, _ doc: Document, _ book: Document,
                                    _ connection: LearningAuditConnection) async throws {
        let name = v.aiService.provider.name
        let gemini = v.aiService.provider == .gemini
        let promptCount = connection.count
        var previousOpens = 0, requestStart = 0, totalBytes = 0, unsharedBytes = 0
        if case let .copilot(mock) = connection {
            previousOpens = mock.opened
            requestStart = mock.requests.count
        }
        var observations = [(Bool,String)]()
        func observe(_ passed: Bool, _ description: String) {
            observations.append((passed, name + " Learning " + description))
            if !passed { print("OBSERVED FAIL: \(name) Learning \(description)"); fflush(stdout) }
        }
        func entries() -> [[String:Any]] { doc.learningState?["conversation"] as? [[String:Any]] ?? [] }
        func select(_ source: String) async throws {
            v.refreshLearningWorkspace(doc)
            let id = v.jsString(source)
            try await wait("Learning offers the requested context") {
                guard let ready = try? await doc.web.evaluateJavaScript("""
                    Array.from(document.querySelectorAll('#workspaceChoice:enabled option')).some(o => o.value === \(id))
                    """) else { return false }
                return ready as? Bool == true
            }
            _ = try await doc.web.evaluateJavaScript("""
                (() => { const choice = document.getElementById('workspaceChoice');
                  choice.value=\(id); choice.dispatchEvent(new Event('change')); return true })()
                """)
            try await wait("Learning selected its approved context") { doc.learningSourceID == source }
        }
        try await wait("Learning audit account on Send") {
            guard doc.learningRendererReady, !v.aiService.isCheckingAccount,
                  let hint = try? await doc.web.evaluateJavaScript("document.getElementById('sendHelp')?.textContent")
            else { return false }
            return (hint as? String)?.contains(name) == true
        }
        // The first lesson, whose record opens with the page's welcome and then the lesson's challenge: neither goes to
        // Microsoft Copilot, so its questions continue one conversation (Windows 5.4.13, second candidate).
        if doc.learningSourceID != "__none__" { try await select("__none__") }
        let firstOpen = previousOpens
        let firstRequest = requestStart
        var fullReference = ""
        func ask(_ tag: String, _ question: String, expected: [String] = [], continues: Bool = false) async throws {
            let before = connection.count, rows = entries().count
            let reply = connection.answer("QZ_AUDIT_REPLY_" + tag)
            try await wait("Learning ready for " + tag) {
                let ready = try? await doc.web.evaluateJavaScript("!!(document.querySelector('#send:enabled') && document.getElementById('question'))")
                return doc.learningTask == nil && ready as? Bool == true
            }
            _ = try await v.learningJavaScript(doc, """
                ({ok:(document.getElementById('question').value=\(v.jsString(question)),document.getElementById('send').click(),true)})
                """)
            try await wait("Learning final reply " + tag) {
                guard doc.learningTask == nil, connection.count > before, entries().count > rows,
                      let last = entries().last else { return false }
                return last["role"] as? String == "assistant" && last["text"] as? String == reply
            }
            let (raw,json) = try connection.capture(question)
            let records = json["approvedSnapshots"] as? [[String:Any]] ?? []
            let earlier = json["earlierMessages"] as? [Any] ?? []
            let reference = json["reference"] as? String ?? ""
            let current = json["currentQuestion"] as? String ?? ""
            let plain = gemini && expected.isEmpty
            // A lesson's own conversation with Microsoft Copilot has each row without the lesson label that its context
            // already gives (Windows LessonHistory). Every other request keeps the page's label.
            let bare = v.aiService.provider == .copilot && expected.isEmpty && tag != "OMIT"
            let exact = plain ? raw == question : gemini || bare ? current == question :
                current.hasPrefix("[Lesson context: ") && current.hasSuffix("]\n" + question)
            observe(connection.count == before + 1 && exact, tag + " sends exactly one current question")
            guard let entry = entries().last, let id = entry["id"] as? String else { throw CopilotFailure.changed }
            let sources = entry["workspaceSources"] as? [String] ?? []
            let bindings = doc.learningRContexts[id]?["rData"] ?? ""
            let permitted = !expected.isEmpty
            if permitted {
                let columns = records.first?["columns"] as? [[String:Any]]
                let values = columns?.first?["values"] as? [String]
                observe(records.count == 1 && columns?.count == 1 && values == expected &&
                        records.first?["firstRow"] as? Int == 2 && records.first?["lastRow"] as? Int == 4 &&
                        !raw.contains("unselected_QZ"), tag + " sends only the A2:A4 snapshot")
                observe(sources == [book.title] && !bindings.isEmpty && bindings.contains(expected[0]) &&
                        !bindings.contains("unselected_QZ"), tag + " has the current local receipt and R binding")
            } else {
                observe(records.isEmpty && (tag == "OMIT" || sources.isEmpty) && bindings.isEmpty && !raw.contains("QZAGE") &&
                        !raw.contains("unselected_QZ") && !raw.contains("77339") && !raw.contains("QZ_FAR_CELL"),
                        tag + " has no data, receipt or R binding")
            }
            // What was said while a workbook was shared stays in the lesson's conversation while that workbook stays
            // approved, whatever has since been edited or left out, and leaves it when the approval ends (Windows
            // LessonHistory). Gemini has the question alone.
            if tag == "EDIT" || tag == "OMIT" {
                observe(gemini || raw.contains("QZ_AUDIT_REPLY_GRANT") && raw.contains("QZ_SHARED_GRANT"),
                        tag + " keeps the earlier exchange while its workbook stays approved")
            }
            if tag == "OFF" || tag == "CLEAN" {
                observe(!raw.contains("QZ_AUDIT_REPLY_GRANT") && !raw.contains("QZ_SHARED_GRANT") &&
                        !raw.contains("QZ_AUDIT_REPLY_EDIT") && !raw.contains("QZ_SHARED_EDIT"),
                        tag + " excludes every exchange that had the workbook")
            }
            if tag == "OMIT" {
                let shown = try await doc.web.evaluateJavaScript("""
                    document.getElementById('noticeBanner').hidden ? '' : document.getElementById('notice').textContent
                    """)
                observe((shown as? String)?.contains(ScriptAIContext.snapshotTooLarge) == true &&
                        sources == [book.title + " (no cells sent)"] && (gemini || !earlier.isEmpty),
                        "an oversized sheet warns where the reply ends and is named as sent without cells")
            }
            if gemini {
                observe(earlier.isEmpty && reference.isEmpty, tag + " keeps Gemini question-only without lesson history")
            }
            if case let .copilot(mock) = connection {
                let creates = mock.opened - previousOpens
                let work = mock.requests.dropFirst(requestStart).filter { $0.url?.host == "workiq.svc.cloud.microsoft" }
                let bytes = work.reduce(0) { $0 + ($1.httpBody?.count ?? 0) }
                totalBytes += bytes
                let refBytes = reference.utf8.count
                print("SIMULATED Learning \(tag) chats=\(connection.count-before) creates=\(creates) requests=\(work.count) bytes=\(bytes) referenceBytes=\(refBytes) earlierMessages=\(earlier.count) roles=\(earlier.compactMap { (($0 as? [String:String])?["role"] ?? "?").prefix(1) }.joined()) snapshots=\(records.count)")
                fflush(stdout)
                observe(creates == (continues ? 0 : 1) && work.count == creates + 1,tag + " opens or reuses the correct conversation")
                if tag == "A" {
                    fullReference = reference
                    // The first question of the first lesson: the lesson once and the question alone, with neither the
                    // page's welcome nor the lesson's challenge before it as an earlier message.
                    let welcome: Bool = raw.contains("Welcome. We can start")
                    observe(earlier.isEmpty && !welcome, "A goes alone, without the page's welcome or the lesson's challenge as earlier messages")
                }
                if continues {
                    observe(reference.isEmpty && earlier.isEmpty && !raw.contains("CURRENT TEACHING LEVEL") &&
                            raw.contains("No tools"), tag + " preserves instructions without repeating the lesson or earlier exchanges")
                } else {
                    observe(!reference.isEmpty && reference == fullReference && reference.contains("CURRENT TEACHING LEVEL"),
                            tag + " provides the complete same lesson on a fresh conversation")
                }
                previousOpens = mock.opened
                requestStart = mock.requests.count
                if tag == "C" {
                    unsharedBytes = totalBytes
                    print("SIMULATED Learning first three chats=\(connection.count-promptCount) creates=\(mock.opened-firstOpen) bytes=\(unsharedBytes)")
                }
            }
        }
        try await ask("A", "How does sampling affect precision?")
        try await ask("B", "Give a practical illustration.", continues:true)
        try await ask("C", "How can I explain this to students?", continues:true)
        try await select(book.id)
        v.aiSharing.approve([book.id])
        try await ask("GRANT", "Discuss the observations QZ_SHARED_GRANT.", expected:["26","53","68"])
        let version = book.gridVersion
        _ = try await book.web.evaluateJavaScript("statsDirectGrid.setCellText({col:0,row:1,text:'77339'});true")
        try await wait("Learning changed A2") {
            guard book.gridVersion > version, book.aiWorksheet?.label == "A2:A4" else { return false }
            return (try? await book.web.evaluateJavaScript("statsDirectGrid.worksheetAIData(statsDirectGrid.copilotSelection()).columns[0].values[0]")) as? String == "77339"
        }
        try await ask("EDIT", "Check the revised range QZ_SHARED_EDIT.", expected:["77339","53","68"])
        let edited = book.gridVersion
        _ = try await book.web.evaluateJavaScript("""
            statsDirectGrid.setCellText({col:0,row:4001,text:'QZ_FAR_CELL'});
            statsDirectGrid.selectCells({x:0,y:1,width:1,height:1});true
            """)
        try await wait("Learning cursor on oversized sheet") {
            guard book.gridVersion > edited, book.aiWorksheet?.singleCell == true else { return false }
            return (try? await book.web.evaluateJavaScript("statsDirectGrid.copilotSelection().notice")) as? String == "large"
        }
        try await ask("OMIT", "What information do you have now?")
        try await select("__none__")
        try await ask("OFF", "Discuss measurement variability.")
        try await ask("CLEAN", "Give a clear example.", continues:true)
        if case let .copilot(mock) = connection {
            let requests = mock.requests.dropFirst(firstRequest).filter { $0.url?.host == "workiq.svc.cloud.microsoft" }.count
            print("SIMULATED Learning total chats=\(connection.count-promptCount) creates=\(mock.opened-firstOpen) requests=\(requests) bytes=\(totalBytes)")
            fflush(stdout)
        }
        for (passed, description) in observations { try check(passed,description) }
    }
}
