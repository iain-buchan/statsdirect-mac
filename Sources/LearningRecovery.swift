import Cocoa
import WebKit

extension Viewer {
    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        guard let doc = document(for: webView) else { return }
        if let pane = doc.rConsolePane { pane.load(); return }
        if doc.kind == "grid" {
            if doc.recoveryParent != nil { abandonWorksheetRecovery(doc); return }
            guard !doc.gridUnavailable else { return }
            let unsaved = doc.gridDirty || doc.gridValuePending
            doc.gridUnavailable = true
            // WebKit may complete an outstanding read with an unsupported-result
            // error before it tells the host that this renderer has terminated.
            if let panel = doc.gridReadErrorPanel, panel.sheetParent === window {
                window.endSheet(panel)
            }
            doc.gridReadErrorPanel = nil
            doc.gridValuePending = false
            doc.gridVersion += 1
            doc.distributedExampleSheetNames = nil
            doc.aiWorksheet = nil
            worksheetAI?.worksheetStateChanged(doc)
            if !doc.canRecoverWorksheet { doc.worksheetRecovery = nil }
            let loss = doc.canRecoverWorksheet
                ? " Recover the edits received before the interruption in a new workbook. Check the last entry. Unconfirmed typing may be missing."
                : unsaved ? " Unsaved worksheet edits could not be recovered." : ""
            let label = NSTextField(wrappingLabelWithString: "The worksheet stopped." + loss)
            let button = NSButton(title: doc.openedFileURL == nil ? "New Data Workbook" : "Reopen Saved Workbook",
                                  target: self, action: #selector(reopenStoppedWorksheet(_:)))
            button.identifier = NSUserInterfaceItemIdentifier(doc.id)
            let panel = NSStackView(views: [label])
            if doc.canRecoverWorksheet {
                let recover = NSButton(title: "Recover Worksheet", target: self, action: #selector(recoverWorksheet(_:)))
                recover.identifier = NSUserInterfaceItemIdentifier(doc.id)
                panel.addArrangedSubview(recover)
            }
            panel.addArrangedSubview(button)
            panel.orientation = .vertical
            panel.alignment = .leading
            panel.spacing = 10
            panel.edgeInsets = NSEdgeInsets(top: 16, left: 16, bottom: 16, right: 16)
            doc.item.view = panel
            if let pick = doc.worksheetRangePick, let form = documents.first(where: { $0.id == pick.formID }) {
                operationScript(form, "worksheetRangesPicked", ["token": pick.token, "error": "The source worksheet stopped."])
            }
            doc.worksheetRangePick = nil
            for guide in propensityGuides where guide.workbook === doc { guide.workbookStopped() }
            for form in documents where form.kind == "operation" && form.operationSnapshotSourceID == doc.id {
                invalidateOperationSource(form, Self.stoppedWorksheetMessage)
            }
            status.stringValue = "The worksheet stopped."
            return
        }
        guard doc.kind == "learn" else { return }
        doc.learningRendererReady = false; doc.learningNeedsRecovery = true
        // The host retains portfolio state and the latest reply event. A reply can
        // continue while this page is unavailable; no replacement request is sent.
        webView.configuration.userContentController.removeScriptMessageHandler(forName:"statsDirectLearn")
        let label = NSTextField(wrappingLabelWithString:"The Learning window stopped. Reopen it to continue with your saved conversation.")
        let reopen = NSButton(title:"Reopen Learning",target:self,action:#selector(openLearning))
        let panel = NSStackView(views:[label,reopen]); panel.orientation = .vertical; panel.spacing = 12
        doc.item.view = panel
        status.stringValue = "Learning stopped. Choose Reopen Learning to continue."
    }

    @objc func reopenStoppedWorksheet(_ sender: NSButton) {
        guard let doc = documents.first(where: { $0.id == sender.identifier?.rawValue }), doc.gridUnavailable,
              active === doc else { return }
        if let url = doc.openedFileURL { openDocumentURLs([url]) }
        else { newWorksheet() }
    }

    func recoverLearningRenderer(_ doc: Document) {
        guard doc.kind == "learn", doc.learningNeedsRecovery, documents.contains(where:{$0 === doc}) else { return }
        let previous = doc.web
        previous.stopLoading(); previous.navigationDelegate = nil; previous.uiDelegate = nil
        previous.configuration.userContentController.removeScriptMessageHandler(forName:"statsDirectLearn")
        (previous as? ReportWebView)?.document = nil
        let web = Document.makeWebView()
        web.document = doc; doc.web = web; doc.item.view = web
        web.navigationDelegate = self; web.uiDelegate = self
        web.configuration.userContentController.add(self,name:"statsDirectLearn")
        web.configuration.userContentController.addUserScript(learningHostScript)
        doc.learningRendererReady = false; doc.learningNeedsRecovery = false
        let url = root.appendingPathComponent("Learn/index.html")
        doc.initialURL = url
        web.loadFileURL(url,allowingReadAccessTo:doc.access)
    }

    // Also retain received text if the learner closes the failed tab instead of
    // using its Reopen button. It is explicitly marked incomplete when appropriate.
    func retainLearningReplyOnClose(_ doc: Document) {
        guard var state = doc.learningState, let event = doc.learningReplyEvent,
              let value = event["value"] as? [String:Any], let id = value["id"] as? String else { return }
        let complete = event["action"] as? String == "reply"
        let text = complete ? value["text"] as? String ?? "" : event["partial"] as? String ?? ""
        guard !text.isEmpty else { return }
        var rows = state["conversation"] as? [[String:Any]] ?? []
        guard !rows.contains(where:{$0["id"] as? String == id}) else { return }
        var entry: [String:Any] = ["id":id,"at":ISO8601DateFormatter().string(from:Date()),"role":"assistant",
            "text":text + (complete ? "" : ConversationRScript.closingFence(text) + "\n\n[Reply stopped before completion.]"),"source":"StatsDirect AI tutor","lessonId":state["lesson"] as? String ?? ""]
        for key in ["model","responseID","promptVersion","courseSources","workspaceSources","diagnostics"] { if let item = value[key] { entry[key] = item } }
        rows.append(entry); state["conversation"] = rows
        do { try persistLearningState(doc,state) }
        catch let conflict as LearningSaveConflict { status.stringValue = conflict.localizedDescription }
        catch { status.stringValue = "The received reply is kept in memory but could not be saved." }
    }

    func webView(_ webView: WKWebView, requestMediaCapturePermissionFor origin: WKSecurityOrigin,
                 initiatedByFrame frame: WKFrameInfo, type: WKMediaCaptureType,
                 decisionHandler: @escaping (WKPermissionDecision) -> Void) {
        decisionHandler(.deny)
    }
}
