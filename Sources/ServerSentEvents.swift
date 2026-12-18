import Foundation

/// One server-sent event: its name, where the stream gave one, and its data as the bytes that were sent.
struct ServerSentEvent: Equatable {
    var name = ""
    var data = Data()
}

/// A stream that broke the rules of server-sent events, held text that is not UTF-8, or went beyond a limit.
struct ServerSentEventsFailure: Error {}

/// Reads a `text/event-stream` body that arrives in pieces of any size (WHATWG HTML, "Server-sent events"). A line, a
/// character or an event can be split between two pieces: bytes are kept until their line ends, and an event is given out
/// only when the blank line after it arrives. Data stays as bytes, so half of a character never reaches a reader.
/// What is still waiting when the body ends is never given out, as the standard has it ("if the file ends in the middle
/// of an event, before the final empty line, the incomplete event is not dispatched") and as StatsDirect for Windows reads
/// the same streams (ServerSentEvents.cs): a reply whose last event lacks its blank line was interrupted. The limits and
/// the refusal of text that is not UTF-8 are Windows' too.
struct ServerSentEvents {
    /// The most bytes a whole stream may have, and the most that the lines of one event may have.
    let streamLimit: Int
    let eventLimit: Int
    private var line = Data()
    private var event = ServerSentEvent()
    private var hasData = false
    private var size = 0
    private var total = 0
    private var begun = false
    /// The last byte was a carriage return. A line feed that comes next belongs to the same line end.
    private var afterReturn = false

    init(streamLimit: Int, eventLimit: Int) {
        self.streamLimit = streamLimit
        self.eventLimit = eventLimit
    }

    /// Takes the next piece of the body and gives the events that it completed, in order.
    mutating func take(_ piece: Data) throws -> [ServerSentEvent] {
        total += piece.count
        guard total <= streamLimit else { throw ServerSentEventsFailure() }
        var events = [ServerSentEvent](), rest = piece[...]
        if !rest.isEmpty {
            if afterReturn, rest.first == 0x0A { rest = rest.dropFirst() }
            afterReturn = false
        }
        while let end = rest.firstIndex(where: { $0 == 0x0A || $0 == 0x0D }) {
            try keep(rest[..<end])
            if let finished = try endLine() { events.append(finished) }
            var next = rest.index(after: end)
            if rest[end] == 0x0D {
                if next == rest.endIndex { afterReturn = true }
                else if rest[next] == 0x0A { next = rest.index(after: next) }
            }
            rest = rest[next...]
        }
        try keep(rest)
        return events
    }

    private mutating func keep(_ bytes: Data.SubSequence) throws {
        guard !bytes.isEmpty else { return }
        size += bytes.count
        guard size <= eventLimit else { throw ServerSentEventsFailure() }
        line.append(contentsOf: bytes)
    }
    private mutating func endEvent() -> ServerSentEvent? {
        defer { event = ServerSentEvent(); hasData = false; size = 0 }
        return hasData ? event : nil
    }
    private mutating func endLine() throws -> ServerSentEvent? {
        defer { line.removeAll(keepingCapacity: true) }
        // A line is read whole, and one that is not UTF-8 is refused, not guessed.
        guard String(data: line, encoding: .utf8) != nil else { throw ServerSentEventsFailure() }
        var bytes = line[...]
        if !begun {
            begun = true
            if bytes.starts(with: [0xEF, 0xBB, 0xBF]) { bytes = bytes.dropFirst(3) }
        }
        if bytes.isEmpty { return endEvent() }
        // A line that begins with a colon is a comment, which services send to keep a connection open.
        if bytes.first == 0x3A { return nil }
        let colon = bytes.firstIndex(of: 0x3A)
        let field = String(decoding: bytes[..<(colon ?? bytes.endIndex)], as: UTF8.self)
        var value = colon.map { bytes[bytes.index(after: $0)...] } ?? bytes[bytes.endIndex...]
        if value.first == 0x20 { value = value.dropFirst() }
        switch field {
        case "event": event.name = String(decoding: value, as: UTF8.self)
        case "data":
            if hasData { event.data.append(0x0A) }
            event.data.append(contentsOf: value)
            hasData = true
        // "id" and "retry" serve reconnection, which StatsDirect never does: a question is not sent again by itself.
        default: break
        }
        return nil
    }
}

/// The members of an event's JSON, read as StatsDirect for Windows reads them into its records: one that is absent or
/// null is nothing, and one of another kind than its name promises makes the whole event unusable.
enum StreamJSON {
    struct Mismatch: Error {}
    private static func present(_ object: [String:Any]?, _ key: String) -> Any? {
        guard let value = object?[key], !(value is NSNull) else { return nil }
        return value
    }
    static func string(_ object: [String:Any]?, _ key: String) throws -> String? {
        guard let value = present(object, key) else { return nil }
        guard let text = value as? String else { throw Mismatch() }
        return text
    }
    /// A whole number written as one, of the size Windows reads (32 bits): not true or false, and not a number with a
    /// fraction or an exponent.
    static func integer(_ object: [String:Any]?, _ key: String) throws -> Int? {
        guard let value = present(object, key) else { return nil }
        guard let number = value as? NSNumber, CFGetTypeID(number) != CFBooleanGetTypeID(), !CFNumberIsFloatType(number),
              let whole = value as? Int, let small = Int32(exactly:whole) else { throw Mismatch() }
        return Int(small)
    }
    static func object(_ object: [String:Any]?, _ key: String) throws -> [String:Any]? {
        guard let value = present(object, key) else { return nil }
        guard let inner = value as? [String:Any] else { throw Mismatch() }
        return inner
    }
    static func list(_ object: [String:Any]?, _ key: String) throws -> [Any]? {
        guard let value = present(object, key) else { return nil }
        guard let items = value as? [Any] else { throw Mismatch() }
        return items
    }
}

/// Two questions about streamed text, answered on its code units as StatsDirect for Windows answers them, so that an
/// accent joined to a letter never changes what counts as a key or as an empty answer.
enum StreamText {
    /// Nothing but white space, or nothing at all.
    static func isBlank(_ text: String) -> Bool { text.unicodeScalars.allSatisfy(\.properties.isWhitespace) }
    /// The text holds the words, unit for unit.
    static func holds(_ text: String, _ words: String) -> Bool {
        !words.isEmpty && Data(text.utf8).range(of:Data(words.utf8)) != nil
    }
}
