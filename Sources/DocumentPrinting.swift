import Cocoa
import WebKit

extension WKWebView {
    /// This page on paper: its name and the date at the head, the page number at the foot, as Windows 5.4.19 prints a page (UI/PagePrinting.cs).
    /// macOS 27 draws both in the margins, clear of the edge that many printers cannot reach, and only while the view is in a window.
    /// Earlier versions leave them out of a web page, and `PrintedEdges` draws them. The page has the same room either way.
    func pagePrintOperation(title: String, worksheet: NSPrintInfo? = nil) -> NSPrintOperation {
        let info = (worksheet ?? NSPrintInfo.shared).copy() as! NSPrintInfo
        if worksheet == nil {
            info.topMargin = 54; info.bottomMargin = 54; info.leftMargin = 36; info.rightMargin = 36
        }
        if PrintedEdges.needed {
            PrintedEdges.add(to: self, name: title)
            info.topMargin -= PrintedEdges.height
            info.bottomMargin -= PrintedEdges.height
        } else { info.dictionary()[NSPrintInfo.AttributeKey.headerAndFooter] = true }
        // WebKit puts the typing cursor on paper too, where the page has the keyboard.
        evaluateJavaScript("""
        if (!window.statsDirectPrintSheet) {
          window.statsDirectPrintSheet = new CSSStyleSheet();
          window.statsDirectPrintSheet.replaceSync('@media print { * { caret-color: transparent !important; } }');
          document.adoptedStyleSheets = [...document.adoptedStyleSheets, window.statsDirectPrintSheet];
        }
        """)
        let operation = printOperation(with: info)
        operation.jobTitle = title
        if worksheet != nil {
            operation.showsPrintPanel = true
            operation.printPanel.options.insert(.showsPreview)
        }
        return operation
    }
}

/// The head and foot of a printed web page before macOS 27. WebKit asks the page's UI delegate for them (WKUIDelegatePrivate.h, since
/// macOS 10.12), so this one stands in front of the delegate that the page has and hands everything else on to it.
final class PrintedEdges: NSObject, WKUIDelegate {
    @MainActor static var needed: Bool = { if #available(macOS 27, *) { return false } else { return true } }()
    nonisolated static let height: CGFloat = 18
    private static var key: UInt8 = 0
    private let name: String, moment = Date().formatted(date: .numeric, time: .shortened)
    nonisolated(unsafe) private weak var page: NSObject?

    @MainActor static func add(to web: WKWebView, name: String) {
        let behind = (web.uiDelegate as? PrintedEdges)?.page ?? web.uiDelegate as? NSObject
        let edges = PrintedEdges(name: name, page: behind)
        objc_setAssociatedObject(web, &key, edges, .OBJC_ASSOCIATION_RETAIN_NONATOMIC)
        web.uiDelegate = edges
    }
    private init(name: String, page: NSObject?) { self.name = name; self.page = page; super.init() }
    override func responds(to selector: Selector!) -> Bool { super.responds(to: selector) || page?.responds(to: selector) == true }
    override func forwardingTarget(for selector: Selector!) -> Any? { page }

    // WebKit may print from a thread of its own.
    @objc(_webViewHeaderHeight:) nonisolated func headerHeight(_ web: WKWebView) -> CGFloat { Self.height }
    @objc(_webViewFooterHeight:) nonisolated func footerHeight(_ web: WKWebView) -> CGFloat { Self.height }
    @objc(_webView:drawHeaderInRect:forPageWithTitle:URL:) nonisolated func drawHeader(_ web: WKWebView, in rect: CGRect, title: String?, url: URL?) {
        let date = draw(moment, in: rect, atEnd: true)
        draw(name, in: CGRect(x: rect.minX, y: rect.minY, width: max(0, rect.width - date - 12), height: rect.height), atEnd: false)
    }
    @objc(_webView:drawFooterInRect:forPageWithTitle:URL:) nonisolated func drawFooter(_ web: WKWebView, in rect: CGRect, title: String?, url: URL?) {
        guard let operation = NSPrintOperation.current else { return }
        // With a range of pages chosen in the panel, how many the document has is not known here.
        let whole = operation.printInfo.dictionary()[NSPrintInfo.AttributeKey.allPages] as? Bool ?? true
        draw("Page \(operation.currentPage)" + (whole ? " of \(operation.pageRange.length)" : ""), in: rect, atEnd: true)
    }
    /// One line, cut short where it does not fit; the width that it takes.
    @discardableResult nonisolated private func draw(_ text: String, in rect: CGRect, atEnd: Bool) -> CGFloat {
        let style = NSMutableParagraphStyle(); style.lineBreakMode = .byTruncatingTail; style.alignment = atEnd ? .right : .left
        let words = NSAttributedString(string: text, attributes: [.font: NSFont.systemFont(ofSize: 8), .foregroundColor: NSColor.black, .paragraphStyle: style])
        let size = words.size()
        words.draw(with: CGRect(x: rect.minX, y: rect.midY - size.height / 2, width: rect.width, height: size.height), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine])
        return size.width
    }
}

/// A separate offline page prints the complete snapshot, not a virtual grid's
/// visible canvas. The native print sheet supplies preview, page ranges and PDF.
@MainActor final class DocumentPrintView: NSObject, WKNavigationDelegate {
    let web: WKWebView
    /// Never shown, but made at once (`defer: false`): without a real window AppKit leaves the page's name, date and number out.
    private let sheet: NSWindow
    private let title: String
    private var continuation: CheckedContinuation<Void, Error>?
    /// The pages being printed. Each stays, with its window, until its operation has ended.
    private static var printing: Set<DocumentPrintView> = []
    init(title: String) {
        self.title = title
        let configuration = WKWebViewConfiguration()
        configuration.websiteDataStore = .nonPersistent()
        let size = NSRect(x: 0, y: 0, width: 720, height: 900)
        web = WKWebView(frame: size, configuration: configuration)
        sheet = NSWindow(contentRect: size, styleMask: [.borderless], backing: .buffered, defer: false)
        sheet.isReleasedWhenClosed = false; sheet.contentView = web
        super.init(); web.navigationDelegate = self
    }
    static func load(html: String, title: String) async throws -> DocumentPrintView {
        let page = DocumentPrintView(title: title)
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Error>) in
            page.continuation = continuation
            page.web.loadHTMLString("""
            <!doctype html><html><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'"><style>
            body { color:#000; background:#fff; font:11pt -apple-system, sans-serif; }
            h1 {font-size:14pt;} table {border-collapse:collapse;width:100%;table-layout:fixed;}
            th,td {border:1px solid #999;padding:4px 6px;overflow-wrap:anywhere;white-space:pre-wrap;text-align:left;vertical-align:top;}
            thead {display:table-header-group;} tr {break-inside:avoid;} section+section {break-before:page;}
            pre {font:10pt Menlo,monospace;white-space:pre-wrap;overflow-wrap:anywhere;}
            figure {margin:12px 0;break-inside:avoid;} img {max-width:100%;height:auto;}
            /* A diagram fits one page. WebKit prints with the layout's width alone, so the height left on the sheet, upright or on its
               side, A4 or US Letter, under a name of up to two lines, is worked out from that width. */
            .diagram {container-type:inline-size;}
            .diagram svg {display:block;width:auto;height:auto;max-width:100%;max-height:min(569pt,calc(1037pt - 95cqw));}
            .input-entry {color:#0645ad;} .stderr {color:#a32424;}
            </style></head><body>\(html)</body></html>
            """, baseURL: nil)
        }
        return page
    }
    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) { continuation?.resume(); continuation = nil }
    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) { continuation?.resume(throwing: error); continuation = nil }
    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) { self.webView(webView, didFail: navigation, withError: error) }
    func operation(worksheet: NSPrintInfo? = nil) -> NSPrintOperation {
        web.pagePrintOperation(title: title, worksheet: worksheet)
    }
    func print(in window: NSWindow, worksheet: NSPrintInfo? = nil) {
        Self.printing.insert(self)
        operation(worksheet: worksheet).runModal(for: window, delegate: self, didRun: #selector(ended(_:success:contextInfo:)), contextInfo: nil)
    }
    /// WebKit prints from a thread of its own, and AppKit can report the end of the operation there.
    @objc nonisolated private func ended(_ operation: NSPrintOperation, success: Bool, contextInfo: UnsafeMutableRawPointer?) {
        Task { @MainActor in Self.printing.remove(self) }
    }
}
extension Viewer {
    /// The name at the head of a printed page: the tab's, without the mark of a diagram that has changes to save.
    func printTitle(_ doc: Document) -> String { doc.isDiagram ? GraphicalModelsEditor.caption : doc.title }
    func documentPrintHTML(_ doc: Document) async throws -> String {
        if let pane = doc.rConsolePane {
            let snapshot = try? await doc.web.evaluateJavaScript("""
            (()=>{const mode=window.StatsDirectRConsole?.snapshot().mode;
            if(mode==='console'){const copy=document.getElementById('transcript')?.cloneNode(true);
              copy?.querySelectorAll('.plot-actions,button').forEach(node=>node.remove());
              return {mode,html:copy?.innerHTML??''};}
            return {mode:'script',source:document.getElementById('script-source')?.value};})()
            """) as? [String: Any]
            let title = "<h1>\(htmlEscape(doc.title))</h1>"
            if snapshot?["mode"] as? String == "console" { return title + (snapshot?["html"] as? String ?? "") }
            return title + "<pre>\(htmlEscape(snapshot?["source"] as? String ?? pane.sourceText))</pre>"
        }
        if let pane = doc.rPane { return "<h1>\(htmlEscape(doc.title))</h1><pre>\(htmlEscape(pane.editor.string))</pre>" }
        let bridge = doc.isDiagram ? "statsDirectDAG" : doc.kind == "analysis" ? "statsDirectChiSquare" : "statsDirectGrid"
        let value = try await doc.web.evaluateJavaScript("window.\(bridge).printHTML()")
        guard let html = value as? String else { throw LegacyReportError("The \(doc.isDiagram ? "diagram" : "worksheet") is still loading.") }
        return html
    }
}
