import Foundation

/// The request for Microsoft Copilot that a user sends to their IT team, word for word as on Windows. The text is fixed: nothing
/// about the user, their work or this computer is ever added to it.
enum CopilotSetupRequest {
    static let subject = "Enable Microsoft Copilot in StatsDirect"
    static let explanation = "Your organisation needs to set up Microsoft Copilot for StatsDirect. You can send a request to your IT team or copy it into a support ticket."
    /// Said below the request. Looking at it changes nothing: the provider chosen before stays chosen (Windows 5.4.15).
    static func stillUses(_ provider: String) -> String { "Your AI provider is still " + provider + ". Choose it above to return to its account and settings." }
    static let noneChosen = "No AI provider is chosen yet. To use AI in StatsDirect now, choose another provider above."
    static let body = """
        Dear IT Support,

        Could you please review whether I can use Microsoft Copilot with my work or school account in StatsDirect?

        StatsDirect supports a Microsoft Entra application registered by our organisation. IT can make Copilot the only AI provider in StatsDirect. Please review Microsoft Work IQ access, permissions, costs and our information governance requirements before enabling it.

        The setup instructions are in StatsDirect Help under “\(guideTitle)”.

        Many thanks.
        """
    /// What Copy request puts on the clipboard: the subject, a blank line and the same body as the email.
    static let text = subject + "\n\n" + body

    static let guideTitle = "Set up Microsoft Copilot for your organisation"
    static let guide = "Help/basics/copilot_setup.htm"

    /// A draft with no recipient. A line break in a mailto address is CRLF (RFC 6068).
    static let draft: URL = {
        let plain = CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")
        func encoded(_ text: String) -> String {
            text.replacingOccurrences(of: "\n", with: "\r\n").addingPercentEncoding(withAllowedCharacters: plain)!
        }
        return URL(string: "mailto:?subject=" + encoded(subject) + "&body=" + encoded(body))!
    }()
}
