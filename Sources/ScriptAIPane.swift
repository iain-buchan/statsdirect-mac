import Cocoa
import WebKit

@MainActor private final class ScriptAIControlsStack: NSStackView {
    override var isFlipped: Bool { true }
    /// Told the width after each layout, so the sharing check boxes can wrap to it.
    var onLayout: ((CGFloat) -> Void)?
    override func layout() { super.layout(); onLayout?(bounds.width) }
}

@MainActor final class ScriptAIPane: NSObject {
    private static let confirmationNotice="Check the selected content for person identifiers, then confirm before sending."
    final class Conversation {
        let generation = UUID().uuidString
        var messages: [[String:String]]=[]
        var draft=""
        var shareScript=false
        var shareWorkbook=false
        var workbookID: String?
        var reportResultID: String?
        /// The account this conversation's history went to (Use my AI).
        var binding=AIRecipientBinding()
        var sharedHistoryRevision: Int?
        /// The draft a Quick answers item put in the box, while it stands (Windows QuickDraft).
        var quickDraft: String?
    }
    // Microsoft Copilot's routine answers on this computer, and its requests since launch (Windows 5.4.12).
    private let copilotMore=NSPopUpButton(frame:.zero,pullsDown:true)
    private let quickItem=NSMenuItem(title:"Quick answers on this computer",action:nil,keyEquivalent:"")
    private let copilotDraftItem=NSMenuItem(title:"Prepare draft for Copilot",action:nil,keyEquivalent:"")
    private let copilotUsageItem=NSMenuItem(title:"",action:nil,keyEquivalent:"")
    private let reportItem=NSMenuItem(title:AnswerReport.command,action:nil,keyEquivalent:"")
    unowned let viewer: Viewer
    let view=NSView()
    let transcript: AIConversationView
    let input=AIComposerInput()
    private static let warningText="Share reports, workbook data or scripts with ChatGPT for this app session? Confirm again after restarting or selecting a different data document. Do not share person-identifiable data: remove names, dates of birth, patient IDs and identifying free text."
    private static let reminderText="Your question and recent conversation go to ChatGPT when you send. After you turn sharing off, earlier shared messages stay on this Mac."
    private let warning=NSTextField(wrappingLabelWithString:ScriptAIPane.warningText)
    private let reminder=NSTextField(wrappingLabelWithString:ScriptAIPane.reminderText)
    let heading=NSTextField(labelWithString:"AI assistance · ChatGPT")
    let sourceLabel=NSTextField(labelWithString:"")
    let notice=NSTextField(wrappingLabelWithString:"")
    let connection=AIFocusNoteButton(title:AIConnectionText.useMyAI,target:nil,action:nil)
    // The sharing labels are Windows' words (ScriptAIPane.cs), which name ChatGPT; they wrap to the pane's width.
    let shareScript=WorksheetAIWrappingCheckbox(checkboxWithTitle:ScriptAIPane.shareScriptTitle,target:nil,action:nil)
    let shareWorkbook=WorksheetAIWrappingCheckbox(checkboxWithTitle:"Share open workbook data with ChatGPT",target:nil,action:nil)
    let workbookPicker=NSPopUpButton()
    let acknowledgement=WorksheetAIWrappingCheckbox(checkboxWithTitle:"I have checked the documents selected above contain no person identifiers. Remember this confirmation for those documents during this session.",target:nil,action:nil)
    static let shareScriptTitle="Share this script and its output with ChatGPT"
    static let shareReportTitle="Share this report and its displayed results with ChatGPT"
    let sendButton=AIFocusNoteButton(title:"Send question only",target:nil,action:nil)
    let stopButton=NSButton(title:"Stop",target:nil,action:nil)
    let replyActivity=AIReplyActivity()
    let contextButton=NSButton(title:"Sharing for this session ▾",target:nil,action:nil)
    let contextPanel=NSStackView()
    private var activeContext: ScriptAIContext?
    private(set) var visible=false
    private(set) var scriptID: String?
    private(set) var conversations: [String:Conversation]=[:]
    private(set) var requestID: UUID?
    /// The request that the person's Stop ended, so that its task can say so when it ends.
    private var stoppedRequest: UUID?
    private var task: Task<Void,Never>?
    private var partial=""
    /// The model writing the reply now in progress, as ChatGPT named it when the reply began: a stopped reply keeps it.
    private var answeringModel=""
    private var replyID = UUID().uuidString
    private var dockWidth: CGFloat=460
    var conversation: Conversation? { scriptID.flatMap{conversations[$0]} }
    private var sourceDocument: Document? { viewer.documents.first(where:{$0.id==scriptID}) }
    private var isReport: Bool { sourceDocument?.kind == "report" }
    var isBusy: Bool { task != nil }
    // Commands target this window's responder, even while macOS temporarily has
    // no key window (activation, menus or a returning system dialog). A sheet
    // owns its own commands and must not act on the conversation behind it.
    var isFocused: Bool {
        visible && viewer.window.attachedSheet == nil &&
        (viewer.window.firstResponder as? NSView)?.isDescendant(of:view) == true
    }

    init(viewer: Viewer) {
        self.viewer=viewer;transcript=AIConversationView(root:viewer.root);super.init()
        transcript.openR = { [weak self] generation,id,index,shown,before in self?.openCode(generation:generation,messageID:id,blockIndex:index,shown:shown,before:before) }
        transcript.runR = { [weak self] generation,id,index,shown,before in self?.runCode(generation:generation,messageID:id,blockIndex:index,shown:shown,before:before) }
        transcript.unmatched = { [weak self] generation in
            if let self, self.conversation?.generation==generation { self.showNotice(ConversationRScript.unmatchedNotice) }
        }
        transcript.copyCode = { [weak self] generation,id,code in self?.copyCode(generation:generation,messageID:id,code:code) ?? false }
        transcript.replyCodeAction = { [weak self] action, generation, id, shown in
            self?.performReplyCodeAction(action, generation: generation, messageID: id, shown: shown) ?? false
        }
        heading.font = .systemFont(ofSize:13,weight:.semibold)
        heading.setContentCompressionResistancePriority(.defaultLow,for:.horizontal)
        let close=NSButton(title:"×",target:self,action:#selector(hide));close.setAccessibilityLabel("Close AI assistance")
        let fresh=NSButton(image:NSImage(systemSymbolName:"square.and.pencil",accessibilityDescription:"New AI conversation")!,target:self,action:#selector(newConversation))
        fresh.toolTip="Start a new conversation for this document";fresh.setAccessibilityLabel("New AI conversation")
        // These take the keyboard, as AI Assist's do and as on Windows: refusing it kept the account control, its note and the sharing
        // options out of a keyboard user's reach (Claude's retest, 12 December 2026).
        for button in [close,fresh,connection,contextButton] { button.controlSize = .small }
        // More, for Microsoft Copilot, Claude and Google Gemini: quick answers on this computer and a draft for the provider.
        // For Copilot alone, the requests since launch. For every provider, last, the report of an answer once there is one.
        copilotMore.identifier=NSUserInterfaceItemIdentifier("script-ai-more");copilotMore.controlSize = .small
        copilotMore.autoenablesItems=false;copilotMore.setAccessibilityLabel("More");copilotMore.toolTip="More"
        let title=NSMenuItem(title:"More",action:nil,keyEquivalent:"");copilotMore.menu?.addItem(title)
        let quick=NSMenu();quick.autoenablesItems=false
        for (index,draft) in ([WorksheetEconomy.resultDraft]+WorksheetEconomy.termDrafts).enumerated() {
            if index==1 { quick.addItem(.separator()) }
            let item=NSMenuItem(title:draft.title,action:#selector(useQuickDraft(_:)),keyEquivalent:"")
            item.target=self;item.representedObject=draft.question;quick.addItem(item)
        }
        quickItem.identifier=NSUserInterfaceItemIdentifier("copilot-quick");quickItem.submenu=quick
        copilotDraftItem.identifier=NSUserInterfaceItemIdentifier("copilot-draft");copilotDraftItem.target=self
        copilotDraftItem.action=#selector(prepareCopilotDraft);copilotDraftItem.toolTip=WorksheetEconomy.draftHelp
        copilotUsageItem.identifier=NSUserInterfaceItemIdentifier("copilot-usage");copilotUsageItem.isEnabled=false
        reportItem.identifier=NSUserInterfaceItemIdentifier("report-answer");reportItem.target=self;reportItem.action=#selector(reportAnswer)
        for item in [quickItem,copilotDraftItem,copilotUsageItem,reportItem] { copilotMore.menu?.addItem(item) }
        transcript.reportAnswer={ [weak self] in
            guard let self,self.hasAIAnswer else { return nil }
            return { [weak self] in self?.reportAnswer() }
        }
        copilotMore.menu?.delegate=self
        input.changed={ [weak self] in self?.draftEdited() }
        let header=NSStackView(views:[heading,copilotMore,fresh,close]);header.spacing=6
        sourceLabel.font = .systemFont(ofSize:11);sourceLabel.textColor = .secondaryLabelColor;sourceLabel.lineBreakMode = .byTruncatingMiddle
        connection.target=self;connection.action=#selector(connect)
        input.isRichText=false;input.allowsUndo=true;input.font = .systemFont(ofSize:13);input.send={ [weak self] in self?.send() }
        input.isAutomaticQuoteSubstitutionEnabled=false;input.isAutomaticDashSubstitutionEnabled=false
        input.setAccessibilityLabel("Question for AI")
        func scroll(_ text:NSTextView) -> NSScrollView {
            let scroll=NSScrollView();scroll.hasVerticalScroller=true;scroll.borderType = .bezelBorder
            text.isVerticallyResizable=true;text.isHorizontallyResizable=false;text.autoresizingMask=[.width]
            text.textContainer?.widthTracksTextView=true;text.textContainerInset=NSSize(width:8,height:8);scroll.documentView=text
            return scroll
        }
        let history=transcript.view,composer=scroll(input)
        contextButton.target=self;contextButton.action=#selector(toggleContext)
        contextButton.isBordered=false;contextButton.alignment = .left
        contextPanel.orientation = .vertical;contextPanel.alignment = .leading;contextPanel.spacing=5

        warning.font = .systemFont(ofSize:11);warning.textColor = .secondaryLabelColor
        acknowledgement.font = .systemFont(ofSize:11)
        for box in [shareScript,shareWorkbook,acknowledgement] { box.wrapsTitle=true }
        for control in [shareScript,shareWorkbook,acknowledgement] { control.target=self;control.action=#selector(sharingChanged);control.controlSize = .small }
        acknowledgement.action=#selector(acknowledge)
        workbookPicker.target=self;workbookPicker.action=#selector(workbookChanged)
        workbookPicker.setAccessibilityLabel("Workbook to share with AI")
        // The workbook's check box above its picker, so the longer label wraps rather than squeezing the picker.
        let dataRow=NSStackView(views:[shareWorkbook,workbookPicker]);dataRow.orientation = .vertical;dataRow.alignment = .leading;dataRow.spacing=4
        shareWorkbook.setContentHuggingPriority(.required,for:.horizontal)
        for child in [warning,shareScript,dataRow,acknowledgement] { contextPanel.addArrangedSubview(child) }

        reminder.font = .systemFont(ofSize:10);reminder.textColor = .secondaryLabelColor
        sendButton.target=self;sendButton.action=#selector(send);sendButton.toolTip="Send question (⌘Return)"
        stopButton.target=self;stopButton.action=#selector(stop);stopButton.isEnabled=false
        let actions=NSStackView(views:[sendButton,stopButton]);actions.spacing=8
        notice.font = .systemFont(ofSize:11);notice.textColor = .secondaryLabelColor
        let questionLabel=NSTextField(labelWithString:"Your question (Enter sends; Shift+Enter adds a line)"),conversationLabel=NSTextField(labelWithString:"Conversation")
        for label in [questionLabel,conversationLabel] { label.font = .systemFont(ofSize:11,weight:.semibold) }
        // Script AI and Report AI share this heading. It stays in view when the controls above it scroll.
        let conversationHeading=NSStackView(views:[conversationLabel,NSView(),replyActivity])
        conversationHeading.spacing=6
        conversationHeading.detachesHiddenViews=true
        let controls=ScriptAIControlsStack(views:[connection,contextButton,contextPanel,questionLabel,composer,actions,reminder,notice])
        controls.orientation = .vertical;controls.alignment = .leading;controls.spacing=7;controls.detachesHiddenViews=true
        controls.translatesAutoresizingMaskIntoConstraints=false
        controls.onLayout = { [weak self] width in
            guard let self else { return }
            for box in [self.shareScript,self.shareWorkbook,self.acknowledgement] { box.availableTitleWidth=width }
        }
        let controlsScroll=NSScrollView();controlsScroll.hasVerticalScroller=true;controlsScroll.autohidesScrollers=true
        controlsScroll.drawsBackground=false;controlsScroll.documentView=controls
        let controlsHeight=controlsScroll.heightAnchor.constraint(equalTo:controls.heightAnchor)
        controlsHeight.priority = .defaultHigh
        // Short docks scroll the question/sharing controls instead of clipping them
        // or taking away the conversation's minimum reading area.
        // Every assistant shows a reply's explanation first and its R code in one closed Suggested R code section after
        // it, with all the R actions inside: there is no row of R buttons under the conversation, as on Windows
        // (ScriptAIPane.cs, Render).
        let stack=NSStackView(views:[header,sourceLabel,controlsScroll,conversationHeading,history])
        stack.orientation = .vertical;stack.alignment = .leading;stack.spacing=7;stack.detachesHiddenViews=true
        stack.translatesAutoresizingMaskIntoConstraints=false;view.addSubview(stack)
        for child in [header,sourceLabel,controlsScroll,conversationHeading,history] {
            child.widthAnchor.constraint(equalTo:stack.widthAnchor).isActive=true
        }
        for child in [contextButton,contextPanel,questionLabel,composer,reminder,notice,warning,dataRow,acknowledgement] {
            child.widthAnchor.constraint(equalTo:controls.widthAnchor).isActive=true
        }
        for box in [shareScript,shareWorkbook,workbookPicker] { box.widthAnchor.constraint(lessThanOrEqualTo:controls.widthAnchor).isActive=true }
        // Controls inside nested rows are named too (a stack view's own priority does not protect them): squeezed by a
        // short window, the workbook's check box lost its height and its click area (Codex QA, 12 December 2026).
        for child in controls.arrangedSubviews+contextPanel.arrangedSubviews+[shareWorkbook,workbookPicker,sendButton,stopButton,header,sourceLabel,conversationLabel] {
            child.setContentCompressionResistancePriority(.required,for:.vertical)
        }
        NSLayoutConstraint.activate([
            stack.topAnchor.constraint(equalTo:view.topAnchor,constant:8),stack.bottomAnchor.constraint(equalTo:view.bottomAnchor,constant:-8),
            stack.leadingAnchor.constraint(equalTo:view.leadingAnchor,constant:10),stack.trailingAnchor.constraint(equalTo:view.trailingAnchor,constant:-10),
            controls.topAnchor.constraint(equalTo:controlsScroll.contentView.topAnchor),controls.leadingAnchor.constraint(equalTo:controlsScroll.contentView.leadingAnchor),
            controls.widthAnchor.constraint(equalTo:controlsScroll.contentView.widthAnchor),controlsHeight,
            controlsScroll.heightAnchor.constraint(lessThanOrEqualTo:controls.heightAnchor),controlsScroll.heightAnchor.constraint(greaterThanOrEqualToConstant:100),
            composer.heightAnchor.constraint(equalToConstant:82),history.heightAnchor.constraint(greaterThanOrEqualToConstant:100)
        ])
        history.setContentHuggingPriority(.defaultLow,for:.vertical)
        linkKeyViews()
    }
    func open(_ doc: Document, reportResultID: String? = nil) {
        guard ["r","report"].contains(doc.kind) else { return }
        viewer.worksheetAI?.hide()
        if scriptID != doc.id {
            // Another document takes the pane: the reply on its way is stopped and none of it is kept, in the conversation
            // left behind or in this one, as on Windows (ScriptAIPane.cs, Open: Stop() and partial = "").
            saveChoices();endReply(keepingPartial:false);scriptID=doc.id
            if conversations[doc.id]==nil { conversations[doc.id]=Conversation() }
            input.string=conversation!.draft
        }
        if let reportResultID { conversation?.reportResultID=reportResultID }
        shareScript.title=doc.kind=="report" ? Self.shareReportTitle : Self.shareScriptTitle
        heading.stringValue=doc.kind=="report" ? "AI report help · ChatGPT" : "AI assistance · ChatGPT"
        shareScript.state=viewer.aiSharing.shareDocument ? .on:.off
        shareWorkbook.state=viewer.aiSharing.shareWorkbook ? .on:.off
        sourceLabel.stringValue=doc.title
        refreshWorkbooks();offerResultWorkbook(doc,resultID:reportResultID);setContextExpanded(!viewer.aiSharing.accepted);render();updateConnection();linkKeyViews()
        if !visible {
            if viewer.helpPane.visible && viewer.helpPane.view.superview === viewer.workspaceSplit { viewer.helpPane.hide() }
            visible=true;view.autoresizingMask=[.width,.height];view.translatesAutoresizingMaskIntoConstraints=true
            viewer.workspaceSplit.addArrangedSubview(view);viewer.workspaceSplit.adjustSubviews()
            viewer.workspaceSplit.setPosition(max(320,viewer.workspaceSplit.bounds.width-min(dockWidth,viewer.workspaceSplit.bounds.width-320)-viewer.workspaceSplit.dividerThickness),ofDividerAt:0)
        }
        focusComposer()
        Task { @MainActor [weak self] in
            guard let self else { return }
            do { if !TutorPolicy.disabled { try await viewer.aiService.refreshAccount() };updateConnection() }
            catch { showNotice(error.localizedDescription) }
        }
    }
    /// Tab and Shift-Tab take the keyboard through the pane in its visual order, as through AI Assist (WorksheetAIPane linkKeyViews):
    /// from the header through the connection and sharing controls to the question box, Send, Stop and the conversation. The pane joins
    /// the window after the window has made its key view loop, so without this Tab reached nothing in it, not even Send or the control
    /// that names the account (Claude's retest, 12 December 2026). Hidden and disabled controls keep their place, and AppKit's Tab
    /// passes over them. The rest of the window's key view loop is left as it is.
    private func linkKeyViews() {
        var controls: [NSView] = []
        func collect(_ part: NSView) {
            if part is NSButton || part === input || part === transcript.web { controls.append(part); return }
            if let stack = part as? NSStackView { stack.arrangedSubviews.forEach(collect) }
            else if let scroll = part as? NSScrollView { if let document = scroll.documentView { collect(document) } }
            else { part.subviews.forEach(collect) }
        }
        view.subviews.forEach(collect)
        for (previous, next) in zip(controls, controls.dropFirst()) { previous.nextKeyView = next }
    }
    @discardableResult func focusComposer() -> Bool {
        guard visible, viewer.window.attachedSheet == nil, input.window === viewer.window else { return false }
        viewer.window.contentView?.layoutSubtreeIfNeeded()
        let focused = viewer.window.makeFirstResponder(input)
        if focused { input.scrollRangeToVisible(input.selectedRange()) }
        return focused
    }
    /// The workbook offered for sharing when the pane opens for a report: the one the result's record names, as the Windows pane
    /// offers it (ScriptAIPane.OfferResultWorkbookAsync, after Iain found the last activated workbook offered whatever the result
    /// came from) and as Continue in R finds it: the record's input paths and file names, or an unsaved workbook's name, against the
    /// open worksheets. The result is the one the page named; from the menu, the latest with a record. The selection goes through
    /// the viewer's data-document path, as a choice by hand does, so the session's sharing is confirmed again, and the status line
    /// names the workbook; a result without a record, or whose workbook is not open, leaves the box as it was.
    func offerResultWorkbook(_ doc: Document, resultID: String?) {
        guard doc.kind == "report" else { return }
        let entry = resultID != nil ? doc.reportEntries?.first(where:{$0.id==resultID}) : doc.lastRecordEntry
        guard let record=entry?.record, let object=(try? JSONSerialization.jsonObject(with:Data(record.utf8))) as? [String:Any] else { return }
        // A saved workbook by its full path alone, so another open file of the same name is never offered (reliability audit A5).
        guard let workbook=RunRecordR.resultWorkbook(object, in: viewer.documents),
              workbookPicker.selectedItem?.representedObject as? String != workbook.id else { return }
        viewer.selectAIDataDocument(workbook.id)
        if let index=workbookPicker.itemArray.firstIndex(where:{$0.representedObject as? String==workbook.id}) { workbookPicker.selectItem(at:index) }
        saveChoices();updateControls()
        viewer.status.stringValue="The workbook offered for sharing is the result's: "+workbook.title
    }
    func activeDocumentChanged(_ doc: Document) {
        guard visible else { return }
        if ["r","report"].contains(doc.kind) && doc.id != scriptID { open(doc) } else { refreshWorkbooks() }
    }
    func refreshWorkbooks() {
        let id=viewer.aiSharing.dataDocumentID
        workbookPicker.removeAllItems()
        for doc in viewer.documents where doc.kind=="grid" { workbookPicker.addItem(withTitle:doc.title);workbookPicker.lastItem?.representedObject=doc.id }
        if let index=workbookPicker.itemArray.firstIndex(where:{$0.representedObject as? String==id}) { workbookPicker.selectItem(at:index) }
        // Losing a chosen workbook never silently authorises its replacement.
        else if id != nil { shareWorkbook.state = .off;workbookPicker.selectItem(at:-1) }
        if workbookPicker.numberOfItems==0 { shareWorkbook.state = .off }
        saveChoices();updateControls()
    }
    func updateConnection() {
        let snapshot=viewer.aiService.snapshot(checking:viewer.openingTutorConnection && viewer.aiService.account == nil)
        // Use my AI: the control names the provider (connected, it opens AI Options) and says which account receives questions.
        let name = snapshot.provider.name
        let report = viewer.documents.first(where: { $0.id == scriptID })?.kind == "report"
        heading.stringValue = (report ? "AI report help · " : "AI assistance · ") + name
        shareScript.title = (report ? Self.shareReportTitle : Self.shareScriptTitle).replacingOccurrences(of:"ChatGPT",with:name)
        shareWorkbook.title = "Share open workbook data with " + name
        for (field, words) in [(warning, Self.warningText + AIConnectionText.snapshotSharing(snapshot.provider)), (reminder, Self.reminderText)] {
            field.stringValue = words.replacingOccurrences(of:"ChatGPT",with:name)
        }
        connection.title=AIConnectionText.controlTitle(snapshot)
        connection.toolTip=AIConnectionText.controlHelp(snapshot)
        connection.setAccessibilityHelp(connection.toolTip)
        connection.isEnabled = snapshot.state != .disabled && snapshot.state != .restoring
        noteRecipient(snapshot)
        updateControls()
    }
    /// Another account is connected: each conversation whose history went to the earlier one starts afresh below a line
    /// that says so. Messages above it stay on this computer. The line's words follow the current account. While a reply is
    /// still settling (the tutor has stopped it) nothing moves: what it leaves belongs above the line.
    private func noteRecipient(_ snapshot: AIConnectionSnapshot) {
        if let current=snapshot.recipient, !isBusy {
            for chat in conversations.values where chat.binding.isStale(for:current) {
                chat.messages.append(["id":UUID().uuidString,"role":"assistant","text":"","local":"true","aiBoundary":"true"])
                chat.binding.startFresh(at:chat.messages.count)
            }
        }
        if visible { render() }
    }
    /// The account signed out or another connected: the session's document approval was withdrawn. The reply in progress, if
    /// any, was stopped by the tutor, whose error says why, so this neither stops it again nor replaces its notice.
    func sharingWithdrawn() {
        refreshWorkbooks();setContextExpanded(!viewer.aiSharing.accepted);updateControls()
    }
    @objc private func connect() { viewer.useMyAI() }
    @objc func sharingChanged() {
        if shareWorkbook.state == .on { viewer.selectAIDataDocument(workbookPicker.selectedItem?.representedObject as? String) }
        viewer.aiSharing.shareDocument=shareScript.state == .on
        viewer.aiSharing.shareWorkbook=shareWorkbook.state == .on
        saveChoices();updateControls()
    }
    @objc private func workbookChanged() {
        viewer.selectAIDataDocument(workbookPicker.selectedItem?.representedObject as? String)
        saveChoices();updateControls()
    }
    func sessionSharingChanged() {
        if isBusy { endReply(keepingPartial:true) }
        refreshWorkbooks();setContextExpanded(!viewer.aiSharing.accepted);updateControls()
    }
    private func saveChoices() {
        guard let chat=conversation else { return }
        chat.draft=input.string;chat.shareScript=shareScript.state == .on;chat.shareWorkbook=shareWorkbook.state == .on
        if let id=workbookPicker.selectedItem?.representedObject as? String { chat.workbookID=id }
    }
    private func updateControls() {
        let sharing=shareScript.state == .on || shareWorkbook.state == .on
        acknowledgement.state = viewer.aiSharing.accepted ? .on:.off
        acknowledgement.isHidden = !sharing;acknowledgement.isEnabled = !isBusy
        sendButton.title=sharing ? "Send with selected context" : "Send question only"
        sendButton.isEnabled = !isBusy && !TutorPolicy.disabled && viewer.aiService.account != nil && (!sharing || viewer.aiSharing.accepted)
        let snapshot=viewer.aiService.snapshot()
        // Hover, keyboard focus and VoiceOver name the provider and the account that will receive the question.
        sendButton.toolTip=snapshot.state == .connected ? AIConnectionText.send(snapshot) + " (⌘Return)" : AIConnectionText.controlHelp(snapshot)
        sendButton.setAccessibilityHelp(snapshot.state == .connected ? AIConnectionText.send(snapshot) : AIConnectionText.controlHelp(snapshot))
        stopButton.isEnabled=isBusy;shareScript.isEnabled = !isBusy
        updateCopilotMenu()
        replyActivity.update(busy:isBusy)
        shareWorkbook.isEnabled = !isBusy && workbookPicker.numberOfItems>0
        workbookPicker.isEnabled = !isBusy && shareWorkbook.state == .on
        updateContextTitle()
    }
    @objc private func acknowledge() {
        if acknowledgement.state == .on {
            viewer.aiSharing.approve()
            if notice.stringValue==Self.confirmationNotice { showNotice("") }
            setContextExpanded(false);focusComposer()
        } else { viewer.aiSharing.revoke();setContextExpanded(true) }
        updateControls()
    }
    private func setContextExpanded(_ expanded: Bool) {
        contextPanel.isHidden = !expanded
        updateContextTitle()
    }
    private func updateContextTitle() {
        let sharing=shareScript.state == .on || shareWorkbook.state == .on
        if !contextPanel.isHidden { contextButton.title="Sharing for this session ▾" }
        else if sharing && !isBusy && acknowledgement.state != .on { contextButton.title="Confirm sharing for this data document ▸" }
        else if sharing {
            let scope=[shareScript.state == .on ? (isReport ? "report":"script and R output"):nil,shareWorkbook.state == .on ? "workbook":nil].compactMap{$0}.joined(separator:" + ")
            contextButton.title="Sharing: "+scope+" ▸"
        } else { contextButton.title="Question only · Sharing options ▸" }
        contextButton.toolTip=contextPanel.isHidden ? "Review or change what is shared with " + viewer.aiService.provider.name : "Hide sharing options"
        contextButton.setAccessibilityValue(contextPanel.isHidden ? "Collapsed" : "Expanded")
    }
    @objc private func toggleContext() { setContextExpanded(contextPanel.isHidden) }
    func showNotice(_ text: String, warning: Bool = false) {
        notice.stringValue=text
        AIStatusStyle.apply(to:notice,text:text,warning:warning)
    }
    /// A Send that sent nothing, or a question that went without its cells (Windows 5.4.12).
    func warn(_ text: String) { showNotice(text,warning:true) }
    @objc func send() {
        guard !isBusy, let chat=conversation, let source=viewer.documents.first(where:{$0.id==scriptID}), !TutorPolicy.disabled else { return }
        // The box's text exactly as sent: only it leaves the box once the question goes (reliability audit D5).
        let submitted=input.string, question=submitted.trimmingCharacters(in:.whitespacesAndNewlines)
        // A Quick answers draft that was edited, or that would now go to another provider, is not sent on the first press
        // (Windows ConfirmEditedQuickDraft).
        if let quick=chat.quickDraft, viewer.aiService.isChatGPT || submitted != quick {
            chat.quickDraft=nil;showNotice(WorksheetEconomy.changedNotice);return
        }
        guard !question.isEmpty else { warn("Enter a question for AI.");return }
        guard question.count<=8000 else { showNotice("Please shorten this question to 8,000 characters.");return }
        let reportMode=source.kind=="report"
        // The shortcuts of Microsoft Copilot, Claude and Google Gemini (Windows TryCopilotShortcut, 5.4.13): with or without
        // a connected account, and nothing is sent. Outside the worksheet pane Claude and Gemini are asked for a summary
        // as before: only Copilot is spared that request.
        if !viewer.aiService.isChatGPT {
            if viewer.aiService.provider == .copilot, WorksheetEconomy.asksForSummary(question) { showNotice(WorksheetEconomy.summaryElsewhere);return }
            if let answer=WorksheetEconomy.definition(question) { answerLocally(question,answer,submitted:submitted,in:chat);return }
        }
        chat.quickDraft=nil
        guard viewer.aiService.account != nil else {
            // Signed out: Use my AI…; otherwise the words of the state the connection control shows (Retry, sign-in, set-up).
            let snapshot=viewer.aiService.snapshot()
            showNotice(snapshot.state == .signedOut ? "Choose Use my AI… to connect your account first." : AIConnectionText.controlHelp(snapshot));return
        }
        let recipient=viewer.aiService.recipient
        if chat.binding.isStale(for:recipient) {
            noteRecipient(viewer.aiService.snapshot())
            showNotice(AIConnectionText.destinationChanged(viewer.aiService.snapshot(),sent:false));return
        }
        let sharing=shareScript.state == .on || shareWorkbook.state == .on
        guard !sharing || viewer.aiSharing.accepted else { warn(Self.confirmationNotice);return }
        let workbook=shareWorkbook.state == .on ? viewer.documents.first(where:{$0.kind=="grid" && $0.id==workbookPicker.selectedItem?.representedObject as? String}) : nil
        guard shareWorkbook.state != .on || workbook != nil else { showNotice("Choose an open workbook to share.");return }
        if sharing { setContextExpanded(false) }
        let token=UUID();requestID=token;replyID=UUID().uuidString;saveChoices()
        // The paired t test in this report is explained on this computer for Microsoft Copilot (Windows 5.4.12).
        if reportMode, viewer.aiService.provider == .copilot, WorksheetEconomy.asksForExplanation(question) {
            explainLocally(question,submitted:submitted,report:source,in:chat,token:token);return
        }
        let rSessionID=source.rConsolePane?.session.sessionId
        let context=ScriptAIContext(viewer:viewer,script:shareScript.state == .on && !reportMode ? source:nil,workbook:workbook,
            report:shareScript.state == .on && reportMode ? source:nil,reportResultID:chat.reportResultID,active:{[weak self] in self?.requestID==token})
        let sharedNames=[shareScript.state == .on ? source.title:nil,workbook?.title].compactMap{$0}
        activeContext=context
        let usesSnapshots = !viewer.aiService.isChatGPT
        var questionRow=["id":UUID().uuidString,"rSource":context.rSource,"role":"user","text":question,"context":sharedNames.isEmpty ? "Question and conversation only" : "Shared for this question: " + sharedNames.joined(separator:"; ")]
        if usesSnapshots { questionRow["pendingDelivery"]="true" }
        // Only the part of the conversation that went to this account travels with the question.
        if let previous = chat.sharedHistoryRevision, !sharing || previous != viewer.aiSharing.historyRevision {
            chat.binding.keepHistoryLocal(through:chat.messages.count)
        }
        chat.sharedHistoryRevision = sharing ? viewer.aiSharing.historyRevision : nil
        // Neither a question answered or kept on this computer nor one Microsoft Copilot did not answer goes with a later question.
        let messages=chat.binding.shareable(chat.messages).filter { $0["localOnly"] != "true" && $0[WorksheetAIPane.unansweredAttempt] != "true" }+[questionRow]
        let thisReply=replyID
        chat.binding.bind(recipient)
        partial="";answeringModel="";showNotice(sharing ? "Sending the approved context to " + viewer.aiService.provider.name + "…" : "Sending your question and conversation only…")
        var sent=false
        task=Task { @MainActor [weak self] in
            guard let self else { return }
            defer { if requestID==token { task=nil;requestID=nil;activeContext=nil;render();updateConnection() } }
            do {
                var approved = usesSnapshots ? try await context.approvedSnapshot() : nil
                // Microsoft Copilot's questions in one conversation continue one Work IQ conversation while nothing is
                // shared with it (Windows 5.4.13, CopilotScope). The transport still checks every earlier turn.
                if !sharing && viewer.aiService.provider == .copilot && approved?.records.isEmpty == true {
                    approved?.conversationKey = UUID(uuidString: chat.generation)
                    approved?.conversationRevision = String(viewer.aiSharing.historyRevision)
                }
                if let deliver = approved?.delivered {
                    approved?.delivered = {
                        deliver()
                        if let index = chat.messages.firstIndex(where: { $0["id"] == questionRow["id"] }) {
                            chat.messages[index]["pendingDelivery"] = nil
                        }
                    }
                }
                let reference = approved == nil ? try await context.context() : ""
                try context.check()
                // This conversation's history is bounded by the existing provider client.
                chat.messages.append(questionRow)
                // Reliability audit D5: only the text that was sent leaves the box. Anything typed while the shared content was
                // being read stays, even a line break or a space after the question (failure and Stop already put the question back
                // only into an empty box).
                if conversation === chat, input.string == submitted { input.string="" }
                if chat.draft == submitted { chat.draft="" }
                render()
                let reply=try await viewer.aiService.converse(context:reference,messages:messages,tools:context.tools,purpose:reportMode ? .report:.script,progress:{[weak self] text in
                    guard let self,self.requestID==token else { return };self.partial=text;self.replyActivity.gemini=nil;self.render()
                },toolHandler:{ name,args in try await context.call(name,args) },questionNotes:context.questionNotes,recipient:recipient,providerContext:approved,
                modelReported:{[weak self] model in if let self,self.requestID==token { self.answeringModel=model } },
                questionSent:{ [weak self] in
                    sent=true
                    // A shared workbook whose cells could not go with the question is said as the question goes (Windows 5.4.13).
                    if let self, self.requestID==token, self.conversation===chat, let omitted=context.snapshotNotice { self.warn(omitted) }
                },geminiActivity:{[weak self] now in if let self,self.requestID==token { self.replyActivity.gemini=now } })
                try context.check()
                // The reply names the model that answered, as Learning's does; it stays with the reply and is not sent on.
                var replyRow = ["id":replyID,"rData":context.rData,"role":"assistant","text":reply.text,"model":reply.model]
                if let rSessionID, !rSessionID.isEmpty { replyRow["rSessionID"] = rSessionID }
                chat.messages.append(replyRow);partial=""
                // The early line about the allowance, once for each window, takes the status line when it is due. Otherwise a
                // shared workbook whose cells could not go with the question is said here, where the reply ends.
                let allowance = viewer.aiService.takeAllowanceWarning(for:recipient)
                if let unsent = context.snapshotNotice { warn(allowance.map { unsent + " " + $0 } ?? unsent) }
                else if let allowance { showNotice(allowance) }
                else { showNotice(reportMode ? "Reply received. Ask a follow-up about the interpretation or method." : "Reply received. Review suggested code before running it in R.") }
            } catch {
                let accountChanged = error is AIRecipientChanged
                let returned = !sent && takeBack(question,submitted:submitted,id:questionRow["id"],request:token,in:chat,accountChanged:accountChanged)
                // A question that Microsoft Copilot, Claude or Google Gemini was sent and did not answer stays in the transcript and
                // does not go before the same question sent again (Windows 5.4.13). Stop has already kept any part of the reply,
                // under this reply's ID.
                if sent, !accountChanged, usesSnapshots, partial.isEmpty, !chat.messages.contains(where:{ $0["id"]==thisReply }),
                   let row=chat.messages.firstIndex(where:{ $0["id"]==questionRow["id"] }) {
                    chat.messages[row][WorksheetAIPane.unansweredAttempt]="true"
                }
                if stoppedRequest==token {
                    // Stop has kept the part that came. As on Windows and in Worksheet AI Assist, the question waits in its box
                    // unless something else was typed since, and the status line says so, unless a newer question is on its way.
                    stoppedRequest=nil
                    guard requestID==nil, conversation===chat else { return }
                    var back=returned
                    if !back, conversation===chat, input.string.isEmpty { input.string=question;chat.draft=question;back=true }
                    showNotice(back ? "Reply stopped. Your question is kept here." : "Reply stopped.")
                    return
                }
                guard requestID==token else { return }
                // Why a Gemini reply ended stays beside its question (Windows 5.4.12). It is never sent with a later one.
                // A blocked request with nothing shared says how to share (Windows 5.4.17), here and under the question box, and the
                // conversation then also names the Help page closest to the question (Windows 5.4.18).
                let turnReason = viewer.aiService.provider == .gemini && !(error is CancellationError)
                    ? (error as? GeminiFailure).flatMap { $0.kind == .turn ? $0.message : nil } : nil
                let geminiLine = turnReason.map { GeminiText.failureText($0, nothingShared: !sharing, worksheetButton: nil, report: reportMode) }
                let geminiReason = geminiLine.map {
                    $0 + GeminiText.helpLink(turnReason ?? "", nothingShared: !sharing, question: question, help: self.viewer.helpFolder)
                }
                if partial.isEmpty, sent, let geminiReason {
                    chat.messages.append(["id":replyID,"role":"assistant","text":geminiReason,"incomplete":"true","permissionAcknowledgment":"true"])
                }
                savePartialReply(reason:geminiReason);partial=""
                // The allowance and busy sentences say that the question is back only when it has been put back.
                let back=returned || input.string.isEmpty
                if back { input.string=question;chat.draft=question }
                // A question that never left says so where it cannot be missed.
                showNotice(error is CancellationError ? "Reply stopped." : geminiLine ?? AIConnectionText.failure(error,questionBack:back),
                           warning:!sent && !(error is CancellationError))
            }
        }
        updateControls()
    }
    /// A question answered on this computer for Microsoft Copilot, Claude or Google Gemini. Neither row ever travels
    /// (Windows FinishLocal).
    private func answerLocally(_ question: String, _ answer: String, submitted: String, in chat: Conversation) {
        chat.quickDraft=nil
        chat.messages.append(["id":UUID().uuidString,"role":"user","text":question,"localOnly":"true",
                              "context":WorksheetAIPane.localContext(viewer.aiService.provider)])
        chat.messages.append(["id":UUID().uuidString,"role":"assistant","text":WorksheetEconomy.heading+answer,"localOnly":"true"])
        if conversation === chat, input.string == submitted { input.string="" }
        if chat.draft == submitted { chat.draft="" }
        showNotice(WorksheetEconomy.localNotice(for:viewer.aiService.provider))
        render();updateControls()
    }
    /// In the report pane "this" means the result in focus, even with a newer one below. "Latest" means the newest.
    private func explainLocally(_ question: String, submitted: String, report: Document, in chat: Conversation, token: UUID) {
        let shared=shareScript.state == .on, revision=report.reportRevision, focus=chat.reportResultID
        task=Task { @MainActor [weak self] in
            guard let self else { return }
            defer { if requestID==token { task=nil;requestID=nil;render();updateConnection() } }
            do {
                var answer=WorksheetEconomy.needsReport
                if shared, viewer.active === report {
                    var page: [String:Any]
                    if question.range(of:"latest",options:.caseInsensitive) == nil {
                        let snapshot=try await ReportAIContext.snapshot(viewer:viewer,document:report,resultID:focus)
                        var result=snapshot["focusedResult"] as? [String:Any] ?? [:]
                        let id=result["id"] as? String ?? ""
                        if let focus, !focus.isEmpty, id != focus { throw ChatGPTTutor.Failure(message:"The report in front has changed. Send your question again.") }
                        result["operation"]=report.reportEntries?.first { $0.id==id }?.operation ?? ""
                        page=["offset":0,"results":[result]]
                    } else {
                        page=try await ReportAIContext.analysisResults(viewer:viewer,document:report,offset:0)
                    }
                    guard requestID==token, viewer.active === report, report.reportRevision == revision,
                          shareScript.state == .on, viewer.aiSharing.accepted, viewer.aiService.provider == .copilot else {
                        throw ChatGPTTutor.Failure(message:"The report in front has changed. Send your question again.")
                    }
                    answer=WorksheetEconomy.pairedExplanation(page) ?? WorksheetEconomy.otherResult
                }
                guard requestID==token else { return }
                answerLocally(question,answer,submitted:submitted,in:chat)
            } catch {
                guard requestID==token else { return }
                showNotice(error is CancellationError ? "Reply stopped." : AIConnectionText.failure(error,questionBack:true),warning:true)
            }
        }
        updateControls()
    }
    /// Whether the conversation holds an answer from the AI, which can be reported to StatsDirect.
    private var hasAIAnswer: Bool { conversation?.messages.contains(where:AnswerReport.isAnswer) == true }
    @objc private func reportAnswer() { if !viewer.aiService.reportAnswer() { showNotice(AnswerReport.noMail) } }
    private func updateCopilotMenu() {
        let tutor=viewer.aiService, provider=tutor.provider
        let show = !tutor.isChatGPT && !TutorPolicy.disabled
        reportItem.isHidden = !hasAIAnswer
        copilotMore.isHidden = !show && reportItem.isHidden
        for item in [quickItem,copilotDraftItem,copilotUsageItem] { item.isHidden = !show }
        guard show else { return }
        copilotUsageItem.isHidden = provider != .copilot
        if provider == .copilot { copilotUsageItem.title=tutor.copilotUsageText }
        copilotDraftItem.title=WorksheetEconomy.draftTitle(for:provider)
        copilotDraftItem.toolTip=WorksheetEconomy.draftHelp(for:provider)
        let report=viewer.documents.first { $0.id==scriptID }?.kind == "report"
        // Explain the latest paired t test is Copilot's and belongs to a report, with a connected account, as on Windows.
        // The separator that follows it goes with it.
        let explains = provider == .copilot && report && tutor.account != nil
        for item in (quickItem.submenu?.items ?? []).prefix(2) { item.isHidden = !explains }
        let draft=input.string.trimmingCharacters(in:.whitespacesAndNewlines)
        quickItem.isEnabled = !isBusy && input.string.isEmpty && conversation != nil
        copilotDraftItem.isEnabled = !isBusy && !draft.isEmpty && conversation != nil
            && !draft.lowercased().hasPrefix(WorksheetEconomy.prefix(for:provider).lowercased())
    }
    @objc private func useQuickDraft(_ item: NSMenuItem) {
        guard !viewer.aiService.isChatGPT, !TutorPolicy.disabled, !isBusy, input.string.isEmpty,
              let question=item.representedObject as? String, let chat=conversation else { return }
        input.string=question;chat.draft=question;chat.quickDraft=question
        viewer.window.makeFirstResponder(input)
        showNotice(WorksheetEconomy.quickNotice)
    }
    /// Stage the draft for the provider itself: Copilot, Claude or Gemini. The user still chooses Send, with the current
    /// sharing choices in force.
    @objc private func prepareCopilotDraft() {
        let draft=input.string, provider=viewer.aiService.provider
        guard !viewer.aiService.isChatGPT, !TutorPolicy.disabled, !isBusy,
              !draft.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty, let chat=conversation else { return }
        chat.quickDraft=nil
        input.string=WorksheetEconomy.prefix(for:provider)+draft;chat.draft=input.string
        viewer.window.makeFirstResponder(input)
        showNotice(WorksheetEconomy.draftNotice(for:provider))
    }
    private func draftEdited() {
        defer { updateCopilotMenu() }
        guard let chat=conversation, let quick=chat.quickDraft, quick != input.string else { return }
        if input.string.isEmpty { chat.quickDraft=nil }
        if notice.stringValue == WorksheetEconomy.quickNotice { showNotice(input.string.isEmpty ? "" : WorksheetEconomy.editedNotice) }
    }
    /// A question that never left this Mac is not part of the conversation, so no later question takes it along. It waits in
    /// its box instead, whatever stopped it: Stop, sharing withdrawn, a connection that failed or another account.
    /// The box can already hold the user's next draft, or a newer question can be on its way: a copy of this question then
    /// stays in its own conversation, marked as never sent (Windows 5.4.13): before, it was lost. Text typed after the
    /// question while the shared content was read still begins with it (audit D5), so nothing is lost and no copy is made.
    /// True when the question went back into the box on screen.
    private func takeBack(_ question: String, submitted: String, id: String?, request: UUID, in chat: Conversation, accountChanged: Bool) -> Bool {
        guard let id else { return false }
        let active = conversation === chat
        let draft = active ? input.string : chat.draft
        let row = chat.messages.firstIndex { $0["id"] == id }
        defer { if active { render() } }
        let another = !draft.isEmpty && draft != question && !draft.hasPrefix(submitted)
        let newer = active && requestID != nil && requestID != request
        if !accountChanged, another || newer {
            // The box already holds this very question again: nothing is lost, and no copy is made.
            if row == nil && draft == submitted { return false }
            let local = WorksheetAIPane.unsentQuestion(question,id:id)
            if let row { chat.messages[row] = local } else { chat.messages.append(local) }
            return false
        }
        if let row { chat.messages.remove(at:row) }
        // The box keeps what it holds: this question still, text that begins with it, or another account's next draft.
        guard draft.isEmpty else { return false }
        chat.draft=question
        if active { input.string=question }
        return active
    }
    @objc func stop() { stoppedRequest=requestID;endReply(keepingPartial:true) }
    private func endReply(keepingPartial: Bool) {
        if keepingPartial { savePartialReply() }
        task?.cancel();task=nil;requestID=nil;activeContext=nil;partial="";render();updateConnection()
    }
    private func savePartialReply(reason: String? = nil) {
        guard let chat=conversation, !partial.isEmpty else { return }
        // A blank line puts the mark in a paragraph of its own, as Learning and Windows do, wherever the reply stopped.
        var row=["id":replyID,"rData":activeContext?.rData ?? "","role":"assistant",
                 "text":partial+ConversationRScript.closingFence(partial)+"\n\n[Reply stopped before completion.]"+(reason.map { " "+$0 } ?? ""),"incomplete":"true"]
        if !answeringModel.isEmpty { row["model"]=answeringModel }
        chat.messages.append(row)
    }
    @objc func hide() {
        guard visible else { return };saveChoices();endReply(keepingPartial:true);dockWidth=view.frame.width;visible=false
        view.removeFromSuperview();viewer.workspaceSplit.adjustSubviews()
        if let doc=viewer.active, let pane=doc.rConsolePane { pane.focusInput() }
        else if let doc=viewer.active, let pane=doc.rPane { viewer.window.makeFirstResponder(pane.editor) }
        else if let doc=viewer.active, doc.kind=="report" { viewer.window.makeFirstResponder(doc.web) }
    }
    @objc func newConversation() {
        guard let id=scriptID else { return };endReply(keepingPartial:true);conversations[id]=Conversation();input.string=""
        refreshWorkbooks();setContextExpanded(!viewer.aiSharing.accepted);render();showNotice("New conversation: earlier questions and replies are cleared. Your session sharing choice is unchanged.")
    }
    func documentClosed(_ doc: Document) {
        if doc.id==scriptID { hide();scriptID=nil }
        conversations.removeValue(forKey:doc.id)
        if visible { refreshWorkbooks() }
    }
    func shutdown() { task?.cancel();task=nil;requestID=nil;activeContext=nil;transcript.shutdown() }
    /// Copy all R code, as the Windows pane has it: the reply's completed R blocks alone, a blank line between them, and
    /// before them the fixed worksheet values they read, so that the code runs wherever it is pasted (Windows 5.4.10).
    private func copyRBlocks(from reply: String, in messages: [[String:String]], at index: Int) -> Bool {
        let code=ConversationRScript.blocks(reply).map(\.code).joined(separator:"\n\n")
        guard !code.isEmpty else { return false }
        // Windows' limit of 100,000 UTF-16 units, without leaving half a character at the cut.
        let limited=String(code.utf16.prefix(100000)) ?? String(code.utf16.prefix(99999)) ?? ""
        NSPasteboard.general.clearContents()
        return NSPasteboard.general.setString(ConversationRScript.forClipboard(messages,messageIndex:index,code:limited),forType:.string)
    }
    private func performReplyCodeAction(_ action: AIConversationView.ReplyCodeAction, generation: String,
                                        messageID: String, shown: [String]) -> Bool {
        guard visible, !isBusy, !TutorPolicy.disabled, viewer.window.attachedSheet == nil,
              let document = sourceDocument, viewer.active === document,
              let chat = conversation, chat.generation == generation,
              let row = chat.messages.first(where: { $0["id"] == messageID && $0["role"] == "assistant" }),
              let text = row["text"] else { return false }
        let blocks = ConversationRScript.readBlocks(text).filter(\.r)
        guard blocks.count > 1, blocks.count == shown.count,
              zip(blocks, shown).allSatisfy({ $0.0.shown.utf16.elementsEqual($0.1.utf16) }) else {
            showNotice(ConversationRScript.unmatchedNotice)
            return false
        }
        switch action {
        case .copyAllR:
            let index = chat.messages.firstIndex { $0["id"] == messageID && $0["role"] == "assistant" } ?? -1
            return copyRBlocks(from: text, in: chat.messages, at: index)
        case .openAllR:
            guard document.rConsolePane == nil else { return false }
            openCode(generation: generation, messageID: messageID)
        case .runAllR:
            guard document.rConsolePane != nil else { return false }
            runCode(generation: generation, messageID: messageID)
        }
        return true
    }
    /// `shown` is the clicked block's code as the page shows it, and `before` the code the page shows in each R block
    /// before it. With them, the block opened is the one this pane reads at that place, when it shows that text and the
    /// R blocks before it show `before`; otherwise none (ConversationRScript.findBlock).
    func openCode(generation: String,messageID: String,blockIndex: Int = -1,shown: String? = nil,before: [String]? = nil) {
        guard let chat=conversation, chat.generation==generation else { return }
        guard let index=chat.messages.firstIndex(where:{$0["id"]==messageID}) else { showNotice("Wait for the reply to finish before opening its R code.");return }
        var block=blockIndex
        if let shown {
            block=ConversationRScript.findBlock(ConversationRScript.readBlocks(chat.messages[index]["text"] ?? ""),position:blockIndex,shown:shown,before:before)
            guard block>=0 else { showNotice(ConversationRScript.unmatchedNotice);return }
        }
        do {
            let code=try ConversationRScript.build(chat.messages,messageIndex:index,blockIndex:block)
            viewer.makeRScript(script:code,title:"AI suggestion",saved:false,prepareAIScriptPackages:true)
            viewer.status.stringValue="Review the source, earlier examples and suggested R code before choosing Run"
        } catch { showNotice(error.localizedDescription) }
    }
    func runCode(generation: String, messageID: String, blockIndex: Int = -1, shown: String? = nil, before: [String]? = nil) {
        guard visible, !TutorPolicy.disabled, viewer.window.attachedSheet == nil,
              let chat=conversation, chat.generation==generation, let doc=sourceDocument, viewer.active === doc,
              let pane=doc.rConsolePane else { return }
        guard let index=chat.messages.firstIndex(where:{$0["id"]==messageID}), chat.messages[index]["role"]=="assistant" else {
            showNotice("Wait for the reply to finish before running its R code.");return
        }
        // An incomplete reply: its completed code can be copied, or opened for review, but is not run from the conversation
        // (Windows ScriptAIPane.cs, OpenCodeAsync).
        guard chat.messages[index]["incomplete"] != "true" else {
            showNotice("This reply was stopped before it was complete. Copy the code you need, or ask again.");return
        }
        let session=pane.session
        guard !session.sessionId.isEmpty, chat.messages[index]["rSessionID"]==session.sessionId else {
            showNotice("This reply belongs to an earlier R session. Ask again in the current session.");return
        }
        guard session.state=="ready" else { showNotice("Wait for R’s input prompt before running the suggestion.");return }
        var block=blockIndex
        if let shown {
            block=ConversationRScript.findBlock(ConversationRScript.readBlocks(chat.messages[index]["text"] ?? ""),position:blockIndex,shown:shown,before:before)
            guard block>=0 else { showNotice(ConversationRScript.unmatchedNotice);return }
        }
        do {
            let code=try ConversationRScript.executionCode(chat.messages,messageIndex:index,blockIndex:block)
            if session.submit(source:code,origin:"script",preparePackages:true) {
                // Work of the user's own that no R file holds: closing the console asks about the session (as on Windows).
                pane.noteAssistantCodeRan()
                pane.showConsoleOutput()
                showNotice("Running the suggestion in this R session…")
            } else { showNotice("R could not accept the suggestion. Check the console.") }
        } catch { showNotice(error.localizedDescription) }
    }
    /// Copy on a block of the conversation: the page sends the code as it shows it, and what is copied is this pane's
    /// own reading of a block that shows it, with the reply's own tabs, when every block that shows it holds the same
    /// code. Answers whether anything was copied; when the block cannot be matched it says so and copies nothing.
    /// Code that reads worksheet values takes the fixed values it reads with it, before the code (Windows 5.4.10).
    private func copyCode(generation: String,messageID: String,code: String) -> Bool {
        guard let chat=conversation,chat.generation==generation,code.utf8.count<=200000,
              let index=chat.messages.firstIndex(where:{$0["id"]==messageID}) else { return false }
        let blocks=ConversationRScript.readBlocks(chat.messages[index]["text"] ?? "")
        let found=ConversationRScript.findBlock(blocks,position:-1,shown:code,rOnly:false)
        guard found>=0 else { showNotice(ConversationRScript.unmatchedNotice);return false }
        let copied=ConversationRScript.forClipboard(chat.messages,messageIndex:index,code:blocks[found].text)
        NSPasteboard.general.clearContents();NSPasteboard.general.setString(copied,forType:.string)
        return true
    }
    private func render() {
        let messages=conversation?.messages ?? []
        let console=sourceDocument?.rConsolePane
        let canRun: ([String:String])->Bool = { row in
            guard let console, !console.session.sessionId.isEmpty else { return false }
            return row["role"]=="assistant" && row["incomplete"] != "true" && row["rSessionID"]==console.session.sessionId
        }
        let snapshot=viewer.aiService.snapshot()
        var rows: [[String:Any]]=messages.map { row in
            var display: [String:Any]=["id":row["id"] ?? "", "role":row["role"] ?? "assistant",
                                       "text":row["aiBoundary"]=="true" ? AIConnectionText.earlierMessagesStay(snapshot) : row["text"] ?? "",
                                       "context":row["context"] ?? ""]
            if row["local"]=="true" { display["local"]=true }
            if let model=row["model"], !model.isEmpty { display["model"]=model }
            if row["role"] == "assistant" {
                display["rBlockTexts"] = ConversationRScript.readBlocks(row["text"] ?? "").filter(\.r).map(\.shown)
                display["canRun"] = canRun(row)
            }
            return display
        }
        if !partial.isEmpty { rows.append(["id":replyID,"role":"assistant","text":partial,"pending":true]) }
        let intro=isReport ? "Ask what your results mean, how the method works, or which assumptions to check. Report sharing includes text and chart labels. Describe any visual details you want to discuss."
            : "Ask for help understanding, improving or debugging your R script."
        transcript.render(["generation":conversation?.generation ?? "", "messages":rows, "runRInSession":console != nil,
            "collapseR": true, "scriptRCode": true, "busy": isBusy,
            "introduction":intro+"\n\nChoose whether to share documents or ask a question without them. Nothing is sent until you press Send."])
    }
}

/// The question box: Enter sends the question, as the ChatGPT prompt does and as the Windows pane has it (914d325b), and Shift+Enter
/// adds a line, the convention the calculator's input already follows; Command-Return still sends through the window's key monitor.
/// A send with the connection or sharing not ready does what pressing Send would: the pane's own notice.
/// Use my AI: a Send button, or the control that opens AI Options, that shows its tooltip's words in a small note while it has
/// keyboard focus, as Windows does (Windows Claude, 12 December 2026). macOS shows tooltips on hover only, and someone who works
/// by keyboard and sees the screen should still know who receives the question. The note sits above everything in the window and
/// inside it, takes no clicks and no focus, and is hidden from VoiceOver, which reads the same words from the button's help.
final class AIFocusNoteButton: NSButton {
    private let note = AIFocusNote()
    private var hasFocus = false
    private weak var observedClip: NSClipView?
    /// The note while it is shown, for tests.
    var shownFocusNote: NSView? { note.superview == nil ? nil : note }
    override var toolTip: String? { didSet { refreshNote() } }
    override func becomeFirstResponder() -> Bool {
        let became = super.becomeFirstResponder()
        // Where the pane scrolls, as Script AI's controls do in a short window, the button comes into view first (Claude's
        // retest, 12 December 2026: at 850 × 520 Send's note showed while Send itself was scrolled out of sight).
        if became { hasFocus = true; scrollToVisible(bounds); refreshNote() }
        return became
    }
    override func resignFirstResponder() -> Bool {
        let resigned = super.resignFirstResponder()
        if resigned { hasFocus = false; refreshNote() }
        return resigned
    }
    override func viewWillMove(toWindow newWindow: NSWindow?) {
        if let window { NotificationCenter.default.removeObserver(self, name: nil, object: window) }
        if let clip = observedClip { NotificationCenter.default.removeObserver(self, name: NSView.boundsDidChangeNotification, object: clip) }
        observedClip = nil
        if newWindow == nil { hasFocus = false; note.removeFromSuperview() }
        super.viewWillMove(toWindow: newWindow)
    }
    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        if let window {
            for name in [NSWindow.didBecomeKeyNotification, NSWindow.didResignKeyNotification, NSWindow.didResizeNotification] {
                NotificationCenter.default.addObserver(self, selector: #selector(windowChanged), name: name, object: window)
            }
            // The note follows the button when its pane scrolls, and goes while the button is scrolled out of sight.
            if let clip = enclosingScrollView?.contentView {
                clip.postsBoundsChangedNotifications = true
                NotificationCenter.default.addObserver(self, selector: #selector(windowChanged), name: NSView.boundsDidChangeNotification, object: clip)
                observedClip = clip
            }
        }
        refreshNote()
    }
    override func viewDidHide() { super.viewDidHide(); refreshNote() }
    override func viewDidUnhide() { super.viewDidUnhide(); refreshNote() }
    @objc private func windowChanged() { refreshNote() }

    private func refreshNote() {
        guard hasFocus, let window, window.isKeyWindow, let content = window.contentView, !isHiddenOrHasHiddenAncestor,
              !visibleRect.isEmpty, let words = toolTip, !words.isEmpty else { note.removeFromSuperview(); return }
        note.label.stringValue = words
        if note.superview !== content { note.removeFromSuperview(); content.addSubview(note, positioned: .above, relativeTo: nil) }
        let margin: CGFloat = 8, gap: CGFloat = 4, padding = NSSize(width: 6, height: 3)
        let widest = max(80, min(320, content.bounds.width - 2 * margin) - 2 * padding.width)
        let text = note.label.cell?.cellSize(forBounds: NSRect(x: 0, y: 0, width: widest, height: 10_000)) ?? .zero
        let size = NSSize(width: ceil(min(text.width, widest)) + 2 * padding.width, height: ceil(text.height) + 2 * padding.height)
        note.label.frame = NSRect(x: padding.width, y: padding.height, width: size.width - 2 * padding.width, height: size.height - 2 * padding.height)
        let anchor = convert(bounds, to: content)
        let x = min(max(anchor.midX - size.width / 2, margin), max(margin, content.bounds.width - margin - size.width))
        // Below the button where there is room, otherwise above it, and always inside the window.
        let below = content.isFlipped ? anchor.maxY + gap : anchor.minY - gap - size.height
        let above = content.isFlipped ? anchor.minY - gap - size.height : anchor.maxY + gap
        let roomBelow = content.isFlipped ? below + size.height <= content.bounds.height - margin : below >= margin
        let y = min(max(roomBelow ? below : above, margin), max(margin, content.bounds.height - margin - size.height))
        note.frame = NSRect(x: x, y: y, width: size.width, height: size.height)
    }
}

/// The note itself: a tooltip-like box that follows light and dark appearance.
private final class AIFocusNote: NSView {
    let label = NSTextField(wrappingLabelWithString: "")
    init() {
        super.init(frame: .zero)
        identifier = NSUserInterfaceItemIdentifier("ai-focus-note")
        wantsLayer = true
        layer?.cornerRadius = 4
        layer?.borderWidth = 1
        label.font = .toolTipsFont(ofSize: 0)
        label.textColor = .labelColor
        label.setAccessibilityElement(false)
        setAccessibilityElement(false)
        addSubview(label)
    }
    required init?(coder: NSCoder) { nil }
    override var wantsUpdateLayer: Bool { true }
    override func updateLayer() {
        layer?.backgroundColor = NSColor.windowBackgroundColor.cgColor
        layer?.borderColor = NSColor.separatorColor.cgColor
    }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
}

final class AIComposerInput: NSTextView {
    var send: (() -> Void)?
    /// The person changed the text (not the program).
    var changed: (() -> Void)?
    override func didChangeText() { super.didChangeText(); changed?() }
    override func keyDown(with event: NSEvent) {
        if [36,76].contains(event.keyCode), event.modifierFlags.intersection([.command,.control,.option]).isEmpty {
            if event.modifierFlags.contains(.shift) { insertNewlineIgnoringFieldEditor(nil) }
            else { send?() }
        } else { super.keyDown(with:event) }
    }
    /// Tab and Shift-Tab move the keyboard on to the next or previous control, as they do from Learning's question box and from
    /// Windows' question box, so the keyboard reaches Send and the note that names the account (Claude's retest, 12 December 2026:
    /// Tab typed a tab character here instead). Option-Tab still types a tab. With Full Keyboard Access off, macOS lets only text
    /// and lists take the keyboard, so the keyboard then stays here.
    override func insertTab(_ sender: Any?) {
        if let window { window.selectNextKeyView(self) } else { super.insertTab(sender) }
    }
    override func insertBacktab(_ sender: Any?) {
        if let window { window.selectPreviousKeyView(self) } else { super.insertBacktab(sender) }
    }
}

extension ScriptAIPane: NSMenuDelegate {
    /// More's Copilot items follow the provider, the connection and the draft as the menu opens.
    func menuNeedsUpdate(_ menu: NSMenu) { updateCopilotMenu() }
}
