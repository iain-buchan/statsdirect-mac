import Cocoa
import WebKit

/// Telling StatsDirect about an unsuitable AI answer, in the words of Windows 5.4.30 (AnswerReport.cs). The command stands last in the
/// More menu of an AI pane and in the right-click menu of a conversation, once there is an answer from the AI. It opens a draft in the
/// user's own email program. The draft names the version and the AI provider, holds nothing from the conversation, and goes nowhere
/// unless the user sends it.
@MainActor enum AnswerReport {
    static let command = "Report an AI answer…"
    static let address = "info@statsdirect.com"
    static let subject = "AI answer in StatsDirect"
    static let noMail = "Couldn’t open your email app. Please write to " + address + "."

    static func body(provider: String, version: String) -> String {
        ["I would like to report an AI answer in StatsDirect " + version + " for Mac.",
         "AI provider: " + provider,
         "", "What is wrong with the answer:", "", "",
         "The answer (optional; please leave out anything confidential):", "", ""].joined(separator: "\n")
    }
    static func draft(provider: String) -> URL {
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? ""
        return mailDraft(to: address, subject: subject, body: body(provider: provider, version: version))
    }

    /// Whether a row of a conversation is an answer from the AI. A finished reply names its model and a stopped one is marked as
    /// incomplete. What StatsDirect works out on this computer, or says about a reply that did not come, is no answer from the AI.
    static func isAnswer(_ row: [String: String]) -> Bool {
        guard row["role"] == "assistant", row["local"] != "true" else { return false }
        return row["model"] != nil || (row["incomplete"] == "true" && row["permissionAcknowledgment"] != "true"
            && ![WorksheetAIPane.stoppedBeforeText, WorksheetAIPane.noReply].contains(row["text"] ?? ""))
    }

    /// Adds the command to the right-click menu that WebKit is about to show.
    static func extend(_ menu: NSMenu, target: AnyObject, action: Selector) {
        if !menu.items.isEmpty { menu.addItem(.separator()) }
        menu.addItem(withTitle: command, action: action, keyEquivalent: "").target = target
    }
}

/// An email draft for the user's own email program. A line break in a mailto address is CRLF (RFC 6068).
func mailDraft(to recipient: String = "", subject: String, body: String) -> URL {
    let plain = CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")
    func encoded(_ text: String) -> String {
        text.replacingOccurrences(of: "\n", with: "\r\n").addingPercentEncoding(withAllowedCharacters: plain)!
    }
    return URL(string: "mailto:" + recipient + "?subject=" + encoded(subject) + "&body=" + encoded(body))!
}

/// The page of an AI conversation. Its right-click menu ends with the report of an answer, once the conversation holds one.
final class AIConversationWebView: WKWebView {
    /// Asked for each time the menu opens: what the report does, or nil where there is no answer to report.
    var reportAnswer: (() -> (() -> Void)?)?
    private var report: (() -> Void)?
    override func willOpenMenu(_ menu: NSMenu, with event: NSEvent) {
        super.willOpenMenu(menu, with: event)
        ReportWebView.removeNavigation(from: menu)
        report = reportAnswer?()
        if report != nil { AnswerReport.extend(menu, target: self, action: #selector(runReport)) }
    }
    @objc private func runReport() { report?() }
}
