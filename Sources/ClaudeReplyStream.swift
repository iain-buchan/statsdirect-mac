import Foundation

/// A reply from Claude's Messages API as it streams (platform.claude.com, "Streaming Messages", read 18 December 2026).
/// The events are message_start, then for each content block content_block_start, any number of content_block_delta and
/// content_block_stop, then message_delta with the reason the reply stopped, then message_stop; ping can come anywhere,
/// and an error event can follow a 200 status. Each text_delta carries only the new piece, so it is added to its own
/// block. Only text is kept: thinking, signatures, pings and kinds of event that this version does not know are never
/// shown, and nothing of an event is shown but the text it adds.
/// Every rule here is the one StatsDirect for Windows applies to the same stream (ClaudeClient.cs, StreamedAnswer), so
/// that one stream gives one result on both: what is shown, what is refused, and what counts as complete.
struct ClaudeReplyStream {
    private struct Part {
        let type: String
        var text = ""
        /// The length of the text as Windows counts it, in UTF-16 units.
        var units = 0
        var open = true
    }
    private var events = ServerSentEvents(streamLimit:16_777_216,eventLimit:1_048_576)
    private var started = false
    private var parts = [Int: Part]()
    private var stopReason: String?
    /// The message has ended: nothing more is needed from the stream.
    private(set) var stopped = false
    /// Claude declined: what the message had begun to say is taken back.
    var refused: Bool { stopReason == "refusal" }

    /// Takes the next piece of the body. True when the message has ended; nothing after its end is read.
    mutating func take(_ piece: Data) throws -> Bool {
        do { for event in try events.take(piece) where !stopped { try read(event) } }
        catch is ServerSentEventsFailure { throw ClaudeFailure.incomplete }
        catch is StreamJSON.Mismatch { throw ClaudeFailure.incomplete }
        return stopped
    }

    /// The answer text so far, for display only: the text blocks that have text, a blank line between them. A key that the
    /// service sent back fails the reply, and is not shown in part either: an end of the text that could be the key's
    /// beginning, beyond the seven characters that every key starts with, waits for what follows it.
    func shown(without key: String) throws -> String {
        var text = texts.filter { !$0.isEmpty }.joined(separator:"\n\n")
        guard !StreamText.holds(text,key) else { throw ClaudeFailure.incomplete }
        let units = Array(text.utf16), secret = Array(key.utf16)
        var length = min(secret.count - 1,units.count)
        while length > 7 {
            if units[(units.count - length)...].elementsEqual(secret[..<length]) {
                text = String(decoding:units[..<(units.count - length)],as:UTF16.self)
                break
            }
            length -= 1
        }
        return StreamText.isBlank(text) ? "" : text
    }

    /// The whole reply, once the message has ended, or the reason there is none. Part of an answer is never given as a
    /// whole one, nor offered as R code to run.
    func complete(without key: String) throws -> String {
        if ["max_tokens","model_context_window_exceeded"].contains(stopReason) { throw ClaudeFailure.limit }
        if refused { throw ClaudeFailure.refused }
        guard stopped, let stopReason, ["end_turn","stop_sequence"].contains(stopReason),
              !parts.values.contains(where:\.open) else { throw ClaudeFailure.incomplete }
        let all = texts
        guard !all.contains(where:\.isEmpty) else { throw ClaudeFailure.incomplete }
        let answer = all.joined(separator:"\n\n")
        guard !StreamText.isBlank(answer), !StreamText.holds(answer,key) else { throw ClaudeFailure.incomplete }
        return answer
    }

    /// The text blocks in the order of their places in the message.
    private var texts: [String] {
        parts.keys.sorted().compactMap { parts[$0]?.type == "text" ? parts[$0]?.text : nil }
    }
    /// An error that arrives inside a stream, after the 200. Its kind decides, as the same kind does with a status
    /// (ClaudeClient.object); the service's words may repeat the question or the key and are never shown.
    private static func failure(_ error: [String:Any]?) throws -> ClaudeFailure {
        if try StreamJSON.string(try StreamJSON.object(error,"details"),"error_code") == "enforced_spend_limit_reached" { return .billing }
        switch try StreamJSON.string(error,"type") {
        case "authentication_error": return .denied
        case "billing_error": return .billing
        case "invalid_request_error": return .request
        case "permission_error": return .permission
        case "not_found_error": return .model
        case "request_too_large": return .large
        case "rate_limit_error": return .rate
        case "timeout_error": return .timeout
        case "overloaded_error": return .busy
        default: return .unavailable
        }
    }
    private mutating func read(_ event: ServerSentEvent) throws {
        guard let json = try? JSONSerialization.jsonObject(with:event.data,options:[.fragmentsAllowed]) else { throw ClaudeFailure.incomplete }
        // A JSON null says nothing.
        if json is NSNull { return }
        guard let value = json as? [String:Any] else { throw ClaudeFailure.incomplete }
        // Every member that has a meaning here is read before the event is acted on: one of the wrong kind refuses it.
        let type = try StreamJSON.string(value,"type"), index = try StreamJSON.integer(value,"index")
        let message = try StreamJSON.object(value,"message"), block = try StreamJSON.object(value,"content_block")
        let delta = try StreamJSON.object(value,"delta"), error = try StreamJSON.object(value,"error")
        let messageType = try StreamJSON.string(message,"type"), role = try StreamJSON.string(message,"role")
        let blockType = try StreamJSON.string(block,"type"), blockText = try StreamJSON.string(block,"text")
        let deltaType = try StreamJSON.string(delta,"type"), deltaText = try StreamJSON.string(delta,"text")
        let reason = try StreamJSON.string(delta,"stop_reason")
        let failure = try Self.failure(error)
        switch type {
        case "error": throw failure
        case "message_start":
            guard !started, messageType == "message", role == "assistant" else { throw ClaudeFailure.incomplete }
            started = true
        case "content_block_start":
            // A request for a tool, or any block this version cannot show, is not an answer in words.
            guard started, let index, index >= 0, parts.count < 256, parts[index] == nil,
                  let blockType, ["text","thinking","redacted_thinking"].contains(blockType) else { throw ClaudeFailure.incomplete }
            var part = Part(type:blockType)
            if blockType == "text", let blockText { part.text = blockText; part.units = blockText.utf16.count }
            parts[index] = part
        case "content_block_delta":
            guard let index, let part = parts[index], part.open else { throw ClaudeFailure.incomplete }
            // Thinking, its signature and any kind of addition made later are never text to show.
            guard deltaType == "text_delta" else { return }
            guard part.type == "text", let deltaText, part.units + deltaText.utf16.count <= 1_000_000 else { throw ClaudeFailure.incomplete }
            parts[index]?.text.append(deltaText)
            parts[index]?.units += deltaText.utf16.count
        case "content_block_stop":
            guard let index, parts[index]?.open == true else { throw ClaudeFailure.incomplete }
            parts[index]?.open = false
        case "message_delta":
            guard started else { throw ClaudeFailure.incomplete }
            if let reason { stopReason = reason }
        case "message_stop":
            guard started else { throw ClaudeFailure.incomplete }
            stopped = true
        // Pings, and kinds of event added after this version, are not shown or counted.
        default: break
        }
    }
}
