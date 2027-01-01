import Cocoa
import CryptoKit
import WebKit

/// How a stand-in for Claude or Work IQ sends a stream: the body is cut into pieces as a network would cut it, with a
/// delay or a wait before each piece where a check asks for one. No real service is contacted.
@MainActor enum SyntheticStream {
    /// Pieces of uneven sizes, so that lines, events and characters of more than one byte are cut between two pieces.
    nonisolated static func uneven(_ body: Data) -> [Data] { pieces(body,sizes:[1,3,41,7,128,2,509]) }
    /// The whole body in one piece.
    nonisolated static func whole(_ body: Data) -> [Data] { [body] }
    /// One byte at a time.
    nonisolated static func bytes(_ body: Data) -> [Data] { body.map { Data([$0]) } }
    /// Each event in a piece of its own: cut after every blank line, whichever line end the stream uses.
    nonisolated static func byEvent(_ body: Data) -> [Data] {
        var out = [Data](), start = body.startIndex, at = body.startIndex
        func ends(_ marker: [UInt8]) -> Bool {
            at + 1 >= start + marker.count && body[(at + 1 - marker.count)...at].elementsEqual(marker)
        }
        while at < body.endIndex {
            if ends([0x0A,0x0A]) || ends([0x0D,0x0A,0x0D,0x0A]) || ends([0x0D,0x0D]) {
                out.append(body.subdata(in:start..<(at + 1)))
                start = at + 1
            }
            at += 1
        }
        if start < body.endIndex { out.append(body.subdata(in:start..<body.endIndex)) }
        return out
    }
    nonisolated static func pieces(_ body: Data, sizes: [Int]) -> [Data] {
        var out = [Data](), at = body.startIndex, turn = 0
        while at < body.endIndex {
            let end = min(body.endIndex,at + sizes[turn % sizes.count])
            out.append(body.subdata(in:at..<end))
            at = end
            turn += 1
        }
        return out
    }
    /// The text a few characters at a time, counted in Unicode scalars: a character made of several is cut too.
    nonisolated static func parts(_ text: String, of size: Int) -> [String] {
        let scalars = Array(text.unicodeScalars)
        return stride(from:0,to:scalars.count,by:max(1,size)).map { start in
            var part = String.UnicodeScalarView()
            part.append(contentsOf:scalars[start..<min(scalars.count,start + max(1,size))])
            return String(part)
        }
    }
    /// Hands the pieces over as the real network layer does: nothing after Stop, and no more once the reader has all it needs.
    /// `late`: a network layer that goes on handing pieces over after Stop, which the real one never does. What it hands
    /// over is in `afterStop`, so a check can see that the pieces came and that nothing was made of them.
    static var afterStop = 0
    static func send(_ body: Data, cut: (Data) -> [Data], before: ((Int) async throws -> Void)?, late: Bool = false,
                     to piece: @MainActor (Data) throws -> Bool) async throws -> (Int,Data)? {
        let parts = cut(body)
        var failure: Error?
        for (index, part) in parts.enumerated() {
            try await before?(index)
            await Task.yield()
            if late {
                if Task.isCancelled { afterStop += 1 }
                // The reader's own refusal does not stop this layer either: every later piece is still offered.
                do { if try piece(part), failure == nil { return nil } } catch { if failure == nil { failure = error } }
                continue
            }
            try Task.checkCancellation()
            if try piece(part) { return nil }
        }
        try await before?(parts.count)
        if let failure { throw failure }
        try Task.checkCancellation()
        return nil
    }
}

/// Holds a synthetic stream before a chosen piece, so that a check can look at the app while a reply is part-way.
@MainActor final class StreamGate {
    /// Pieces before this index pass. The stream waits before the piece at it.
    var limit = Int.max { didSet { release() } }
    /// The piece the stream last came to.
    private(set) var reached = -1
    /// A well-behaved network layer stops waiting at Stop. One that goes on after Stop waits for the check to let it on.
    var stopsWaiting = true
    private var waiting: CheckedContinuation<Void,Never>?
    private func release() { let held = waiting; waiting = nil; held?.resume() }
    func open() { limit = .max }
    /// Before another stream: no piece has been reached yet.
    func reset() { reached = -1 }
    func pass(_ index: Int) async {
        reached = index
        while index >= limit {
            let stops = stopsWaiting
            if stops && Task.isCancelled { return }
            await withTaskCancellationHandler {
                await withCheckedContinuation { waiting = $0 }
            } onCancel: { Task { @MainActor in if stops { self.release() } } }
        }
    }
}

/// A network that answers inside this process, for the checks of the app's own network layer: a status, a content type and
/// a body that arrives in parts with a delay before each. Nothing leaves the Mac.
final class StreamStub: URLProtocol, @unchecked Sendable {
    struct Script {
        var status = 200
        var type = "text/event-stream"
        var parts = [(after: TimeInterval, bytes: Data)]()
        var failure: URLError.Code?
        /// The failure comes before any status: the service was never reached.
        var unreached = false
        /// The end, or the failure, is not sent until the check calls `letEnd`: after the parts have reached the reader.
        var heldEnd = false
    }
    struct Record {
        var started = 0
        var stopped: Date?
        var sent = [Date]()
        var finished: Date?
    }
    private static let lock = NSLock()
    nonisolated(unsafe) private static var script = Script()
    nonisolated(unsafe) private static var record = Record()
    nonisolated(unsafe) private static var endAllowed = false
    static func prepare(_ next: Script) { lock.withLock { script = next; record = Record(); endAllowed = false } }
    static func letEnd() { lock.withLock { endAllowed = true } }
    static var seen: Record { lock.withLock { record } }
    private static func note(_ change: (inout Record) -> Void) { lock.withLock { change(&record) } }
    private var live = true
    private var isLive: Bool { Self.lock.withLock { live } }
    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
    override func startLoading() {
        let script = Self.lock.withLock { Self.script }
        Self.note { $0.started += 1 }
        guard let url = request.url, let response = HTTPURLResponse(url:url,statusCode:script.status,httpVersion:"HTTP/1.1",
                                                                  headerFields:["Content-Type":script.type]) else { return }
        let queue = DispatchQueue(label:"stream-stub")
        var delay = 0.02
        queue.asyncAfter(deadline:.now() + delay) {
            guard self.isLive, !script.unreached else { return }
            self.client?.urlProtocol(self,didReceive:response,cacheStoragePolicy:.notAllowed)
        }
        for part in script.parts {
            delay += part.after
            queue.asyncAfter(deadline:.now() + delay) {
                guard self.isLive else { return }
                Self.note { $0.sent.append(Date()) }
                self.client?.urlProtocol(self,didLoad:part.bytes)
            }
        }
        queue.asyncAfter(deadline:.now() + delay + 0.02) { self.finish(script,on:queue) }
    }
    private func finish(_ script: Script, on queue: DispatchQueue) {
        guard isLive else { return }
        let allowed: Bool = !script.heldEnd || Self.lock.withLock { Self.endAllowed }
        guard allowed else { queue.asyncAfter(deadline:.now() + 0.02) { self.finish(script,on:queue) }; return }
        Self.note { $0.finished = Date() }
        if let failure = script.failure { client?.urlProtocol(self,didFailWithError:URLError(failure)) }
        else { client?.urlProtocolDidFinishLoading(self) }
    }
    override func stopLoading() {
        Self.lock.withLock { live = false }
        Self.note { if $0.stopped == nil { $0.stopped = Date() } }
    }
}

/// Streamed replies from Claude and Microsoft Copilot: the reading of the events, the app's network layer, the two clients
/// and the rendered app. Every stream is synthetic and is made in this process.
@MainActor enum StreamingChecks {
    static func check(_ ok: Bool, _ what: String) throws { try CopilotChecks.check(ok,what) }
    static func wait(_ what: String, _ condition: () async -> Bool) async throws { try await CopilotChecks.wait(what,condition) }
    /// `part` is a beginning of `whole`, byte for byte: a character cut between two pieces counts as it arrived.
    static func begins(_ whole: String, _ part: String) -> Bool { whole.utf8.starts(with:part.utf8) }
    /// Every text is a beginning of the next one: text only ever grows, and none of it is shown twice.
    static func grows(_ texts: [String]) -> Bool { zip(texts,texts.dropFirst()).allSatisfy { begins($1,$0) } }
    static let fence = String(repeating:"\u{60}",count:3)
    /// Words in several scripts, an emoji outside the basic plane and one made of three joined characters.
    static let unicode = "α 🧪 é 汉字 👩‍🔬"

    // MARK: Server-sent events

    static func events(_ body: Data, cut: (Data) -> [Data]) throws -> [ServerSentEvent] {
        var reader = ServerSentEvents(streamLimit:16_777_216,eventLimit:1_048_576), out = [ServerSentEvent]()
        for piece in cut(body) { out += try reader.take(piece) }
        return out
    }
    static func eventChecks() throws {
        let json = "{\"a\":\"\(unicode)\"}"
        let text = "event: first\ndata: \(json)\n\n: keep-alive\n\nid: 7\nretry: 100\ndata:no space\ndata: second line\n\nevent: last\ndata: end\n\n"
        let expected = [ServerSentEvent(name:"first",data:Data(json.utf8)),
                        ServerSentEvent(name:"",data:Data("no space\nsecond line".utf8)),
                        ServerSentEvent(name:"last",data:Data("end".utf8))]
        for (name, ending) in [("LF","\n"),("CRLF","\r\n"),("CR","\r")] {
            let body = Data(text.replacingOccurrences(of:"\n",with:ending).utf8)
            try check(try events(body,cut:SyntheticStream.whole) == expected,"events read with \(name) line ends: names, joined data lines, comments and other fields left out")
            try check(try events(body,cut:SyntheticStream.bytes) == expected,"the same events when the body arrives one byte at a time (\(name))")
            var same = true
            for at in 1..<body.count {
                let two = [body.subdata(in:0..<at),body.subdata(in:at..<body.count)]
                if try events(body,cut:{ _ in two }) != expected { same = false }
            }
            let places: Int = body.count - 1
            try check(same,"the same events for every place the body can be cut in two, inside a character or a line end (\(name), \(places) places)")
        }
        var reader = ServerSentEvents(streamLimit:16_777_216,eventLimit:1_048_576)
        try check(try reader.take(Data("data: x\n".utf8)).isEmpty,"an event is not given out before its blank line")
        try check(try reader.take(Data("\n".utf8)) == [ServerSentEvent(name:"",data:Data("x".utf8))],"the blank line gives the event")
        // The standard's rule, and Windows': what waits for its blank line when the body ends is never given out.
        let unfinished = try events(Data("data: one\n\ndata: last".utf8),cut:SyntheticStream.bytes)
        let unclosed = try events(Data("data: one\n\ndata: last\n".utf8),cut:SyntheticStream.bytes)
        let one = [ServerSentEvent(name:"",data:Data("one".utf8))]
        try check(unfinished == one && unclosed == one,"a last event whose blank line never came is not given out, with or without its line end")
        let marked = Data([0xEF,0xBB,0xBF]) + Data("data: x\n\n".utf8)
        try check(try events(marked,cut:SyntheticStream.bytes) == [ServerSentEvent(name:"",data:Data("x".utf8))],"a byte order mark at the start is not data")
        try check(try events(Data("event: ping\n\ndata: x\n\n".utf8),cut:SyntheticStream.whole) == [ServerSentEvent(name:"",data:Data("x".utf8))],
                  "an event with no data is not given out, and its name does not pass to the next")
        // Windows' limits (ServerSentEvents.cs): so many bytes for the lines of one event, and so many for the whole stream.
        func refused(_ body: Data, stream: Int = 1_000_000, event: Int = 100_000) -> Bool {
            var limited = ServerSentEvents(streamLimit:stream,eventLimit:event)
            do { for piece in SyntheticStream.uneven(body) { _ = try limited.take(piece) }; return false }
            catch { return error is ServerSentEventsFailure }
        }
        let line = Data("data: ".utf8) + Data(repeating:0x61,count:194) + Data("\n\n".utf8)
        var longer = Data("data: ".utf8)
        longer.append(Data(repeating:0x61,count:195))
        longer.append(Data("\n\n".utf8))
        let within: Bool = !refused(line,event:200), beyond: Bool = refused(longer,event:200)
        try check(within && beyond,"an event of 200 bytes is read and one of 201 is refused, when the limit is 200")
        var two = line, three = line
        two.append(line)
        three.append(two)
        try check(!refused(three,event:200),"the limit is for one event: three in a row, each within it, are read")
        let atLimit: Bool = !refused(two,stream:404), past: Bool = refused(two,stream:403)
        try check(atLimit && past,"a stream beyond its own limit is refused, and one at the limit is read")
        let notText = Data("data: ".utf8) + Data([0xC3,0x28]) + Data("\n\n".utf8), inComment = Data(": ".utf8) + Data([0xFF]) + Data("\ndata: x\n\n".utf8)
        try check(refused(notText) && refused(inComment),"text that is not UTF-8 is refused, not guessed, in data or in a comment")
    }

    // MARK: Claude's events

    typealias Claude = ClaudeTestTransport
    static func claudeEvents(_ text: String, reason: String = "end_turn", size: Int = 5) -> [String] {
        var out = [Claude.start] + Claude.thinking
        out.append(Claude.event("content_block_start",["index":1,"content_block":["type":"text","text":""]]))
        out += SyntheticStream.parts(text,of:size).map { Claude.delta($0) }
        return out + [Claude.event("content_block_stop",["index":1])] + Claude.end(reason)
    }
    /// Reads a stream as the client does and gives the text to show after each piece, then the reply or the reason there
    /// is none.
    static func readClaude(_ events: [String], cut: (Data) -> [Data] = SyntheticStream.byEvent,
                           key given: String? = nil) -> (texts: [String], reply: String?, failure: ClaudeFailure?) {
        var reader = ClaudeReplyStream(), texts = [String]()
        let key = given ?? Claude.b
        do {
            for piece in cut(Data(events.joined().utf8)) {
                let ended = try reader.take(piece)
                texts.append(ended && reader.refused ? "" : try reader.shown(without:key))
                if ended { break }
            }
            guard reader.stopped else { throw ClaudeFailure.interrupted }
            return (texts,try reader.complete(without:key),nil)
        } catch { return (texts,nil,error as? ClaudeFailure) }
    }
    static func claudeFailure(_ events: [String]) -> ClaudeFailure? { readClaude(events).failure }
    static func claudeEventChecks() throws {
        let answer = "First paragraph with \(unicode).\n\n\(fence)r\nx <- c(1, 2, 3)\nmean(x)\n\(fence)\n\nLast line."
        let usual = claudeEvents(answer)
        let read = readClaude(usual)
        try check(read.reply == answer && read.texts.last == answer,"Claude: the whole reply is the text pieces joined, exactly")
        try check(grows(read.texts) && read.texts.allSatisfy { begins(answer,$0) },"Claude: after every event the text is a beginning of the reply, never repeated")
        try check(Set(read.texts).count > 10 && read.texts.first == "","Claude: the text grows event by event, and thinking adds none")
        let leaked = read.texts.contains { $0.contains("PRIVATE") || $0.contains("content_block") || $0.contains("event:") }
        try check(!leaked,"Claude: thinking, its signature and the events themselves are never text")
        for (name, cut) in [("one byte at a time",SyntheticStream.bytes),("unevenly",SyntheticStream.uneven),("whole",SyntheticStream.whole)] {
            let other = readClaude(usual,cut:cut)
            try check(other.reply == answer && grows(other.texts),"Claude: the same reply when the body arrives \(name)")
        }
        let windows = usual.map { $0.replacingOccurrences(of:"\n",with:"\r\n") }
        try check(readClaude(windows,cut:SyntheticStream.uneven).reply == answer,"Claude: the same reply with CRLF line ends")
        // As Anthropic's page writes its events: a space after each colon and comma of the JSON, none added inside its strings.
        func spaced(_ event: String) -> String {
            guard let data = event.range(of:"data: ") else { return event }
            var out = String(event[..<data.upperBound]), inString = false, escaped = false
            for character in event[data.upperBound...] {
                out.append(character)
                if inString {
                    if escaped { escaped = false } else if character == "\\" { escaped = true } else if character == "\"" { inString = false }
                } else if character == "\"" { inString = true } else if character == ":" || character == "," { out.append(" ") }
            }
            return out
        }
        let padded = usual.map(spaced)
        try check(padded[7] != usual[7] && readClaude(padded).reply == answer,"Claude: JSON written with spaces is read the same")
        func block(_ index: Int, _ text: String) -> [String] {
            [Claude.event("content_block_start",["index":index,"content_block":["type":"text","text":""]]),Claude.delta(text,index:index),
             Claude.event("content_block_stop",["index":index])]
        }
        let two = [Claude.start] + block(0,"One.") + Claude.thinking.map { $0.replacingOccurrences(of:"\"index\":0",with:"\"index\":1") } + block(2,"Two.") + Claude.end("end_turn")
        try check(readClaude(two).reply == "One.\n\nTwo.","Claude: text blocks are joined with a blank line, as on Windows")
        let swapped = [Claude.start] + block(3,"B") + block(1,"A") + Claude.end("end_turn")
        try check(readClaude(swapped).reply == "A\n\nB","Claude: blocks are put in their own order")
        let begun = Claude.event("content_block_start",["index":1,"content_block":["type":"text","text":"Begun: "]])
        let withStart = [Claude.start,begun,Claude.delta("then more."),Claude.event("content_block_stop",["index":1])] + Claude.end("end_turn")
        try check(readClaude(withStart).reply == "Begun: then more.","Claude: text given when a block opens is kept")
        let spacedOut = [Claude.start] + block(0,"  Kept as sent. \n") + Claude.end("end_turn")
        try check(readClaude(spacedOut).reply == "  Kept as sent. \n","Claude: the reply is the text as it was sent, with nothing trimmed, as on Windows")
        let emptyBlock = [Claude.start] + block(0,"Words.") + block(1,"") + Claude.end("end_turn")
        try check(claudeFailure(emptyBlock) == .incomplete && readClaude(emptyBlock).texts.last == "Words.","Claude: a text block with no text makes the reply unusable, as on Windows")
        // What is not a whole reply.
        let noEnd = Array(usual.dropLast())
        let cut = readClaude(noEnd)
        try check(cut.failure == .interrupted && cut.texts.last == answer,"Claude: a stream that ends before the message's own end was interrupted, however much text came")
        try check(claudeFailure(Array(usual.prefix(12))) == .interrupted,"Claude: a stream cut in the middle of the text was interrupted")
        try check(ClaudeFailure.interrupted.localizedDescription == "The connection to Claude was lost before the reply was complete. Try again.",
                  "Claude: an interrupted reply has Windows' sentence")
        let judged = Array(claudeEvents(answer,reason:"max_tokens").dropLast())
        try check(claudeFailure(judged) == .interrupted,"Claude: a reason for stopping is judged only when the message's own end has come")
        try check(claudeFailure(usual.filter { !$0.contains("message_delta") }) == .incomplete,"Claude: an end with no reason for stopping is no reply")
        let unclosed = usual.filter { !($0.contains("content_block_stop") && $0.contains("\"index\":1")) }
        try check(unclosed.count == usual.count - 1 && claudeFailure(unclosed) == .incomplete,"Claude: a text block that was never closed is no reply")
        for (reason, failure) in [("max_tokens",ClaudeFailure.limit),("model_context_window_exceeded",.limit),("refusal",.refused),("pause_turn",.incomplete),("tool_use",.incomplete),("something_new",.incomplete)] {
            try check(claudeFailure(claudeEvents(answer,reason:reason)) == failure,"Claude: stopped for \(reason) is \(failure), not a reply")
        }
        try check(claudeFailure(claudeEvents("  \n ")) == .incomplete,"Claude: a reply with no words is no reply")
        for (kind, failure) in [("overloaded_error",ClaudeFailure.busy),("rate_limit_error",.rate),("authentication_error",.denied),("billing_error",.billing),
                                ("permission_error",.permission),("not_found_error",.model),("request_too_large",.large),("invalid_request_error",.request),
                                ("timeout_error",.timeout),("api_error",.unavailable)] {
            let failed = Array(usual.prefix(10)) + [Claude.event("error",["error":["type":kind,"message":"PRIVATE_CLAUDE_DETAIL"]])]
            let reason = claudeFailure(failed)
            try check(reason == failure && reason?.localizedDescription.contains("PRIVATE") == false,"Claude: an error event of kind \(kind) after text is \(failure), without the service's words")
        }
        let unknown = [usual[0],Claude.event("future_event",["text":"PRIVATE_FUTURE"])] + usual.dropFirst(1)
        try check(readClaude(unknown).reply == answer,"Claude: a kind of event this version does not know is passed over")
        let spend = Array(usual.prefix(10)) + [Claude.event("error",["error":["type":"invalid_request_error","details":["error_code":"enforced_spend_limit_reached"]] as [String:Any]])]
        try check(claudeFailure(spend) == .billing,"Claude: an error event for a spending limit that was reached is about the balance, whatever its kind")
        var cited = usual
        cited.insert(Claude.event("content_block_delta",["index":1,"delta":["type":"citations_delta","citation":["cited_text":"PRIVATE_CITED"]]]),at:9)
        try check(readClaude(cited).reply == answer,"Claude: an addition that is not text adds nothing")
        let tool = [Claude.start,Claude.event("content_block_start",["index":0,"content_block":["type":"tool_use","id":"t","name":"n","input":[String:Any]()] as [String:Any]])]
        try check(claudeFailure(tool) == .incomplete,"Claude: a request for a tool is no reply")
        try check(claudeFailure(Array(usual.dropFirst())) == .incomplete,"Claude: events before the message begins are refused")
        try check(claudeFailure([Claude.start] + usual) == .incomplete,"Claude: a second beginning is refused")
        try check(claudeFailure([Claude.start,Claude.delta("x",index:4)]) == .incomplete,"Claude: text for a block that was never opened is refused")
        let late = Array(usual.dropLast(2)) + [Claude.delta("more")] + usual.suffix(2)
        try check(claudeFailure(late) == .incomplete,"Claude: text for a block already closed is refused")
        try check(claudeFailure([Claude.start,"event: x\ndata: {\"type\":\n\n"]) == .incomplete,"Claude: data that is not whole JSON is refused")
        try check(claudeFailure([Claude.start,"data: [1,2]\n\n"]) == .incomplete && claudeFailure([Claude.start,"data: \"words\"\n\n"]) == .incomplete,
                  "Claude: data that is not an event object is refused")
        // As Windows reads an event into its record: nothing where a member is absent or null, a refusal where it is of
        // another kind than its name promises.
        let untyped = [usual[0],"data: {\"index\":1}\n\n","data: null\n\n","data: {\"type\":null,\"delta\":null}\n\n"] + usual.dropFirst(1)
        try check(readClaude(untyped).reply == answer,"Claude: an event with no type, or that is null, is passed over as one of an unknown type is")
        for (what, event) in [("a type that is a number","{\"type\":5}"),("a place that is a word","{\"type\":\"ping\",\"index\":\"1\"}"),
                              ("a place with a fraction","{\"type\":\"ping\",\"index\":1.5}"),("a place that is true","{\"type\":\"ping\",\"index\":true}"),
                              ("an addition that is a list","{\"type\":\"ping\",\"delta\":[]}"),("text that is a number","{\"type\":\"ping\",\"delta\":{\"text\":7}}")] {
            var events: [String] = [usual[0],"data: \(event)\n\n"]
            events.append(contentsOf:usual.dropFirst(1))
            let refusal: ClaudeFailure? = claudeFailure(events)
            try check(refusal == .incomplete,"Claude: an event with \(what) is refused")
        }
        try check(claudeFailure([Claude.start,Claude.event("content_block_start",["index":-1,"content_block":["type":"text","text":""]])]) == .incomplete,
                  "Claude: a block at a place before the first is refused")
        let many = (0...256).map { Claude.event("content_block_start",["index":$0,"content_block":["type":"thinking","thinking":""]]) }
        var all: [String] = [Claude.start], allButOne: [String] = [Claude.start]
        all.append(contentsOf:many)
        allButOne.append(contentsOf:many.dropLast())
        let oneTooMany: ClaudeFailure? = claudeFailure(all), justEnough: ClaudeFailure? = claudeFailure(allButOne)
        try check(oneTooMany == .incomplete && justEnough == .interrupted,"Claude: 256 blocks are read and a 257th is refused")
        let twice = Array(usual.dropLast(2)) + [Claude.event("content_block_stop",["index":1])] + usual.suffix(2)
        try check(claudeFailure(twice) == .incomplete,"Claude: a block closed twice is refused")
        var after = ClaudeReplyStream()
        let more = usual + [Claude.delta("PRIVATE_AFTER_END"),Claude.event("error",["error":["type":"api_error"]])]
        let ended = try after.take(Data(more.joined().utf8))
        try check(ended && (try after.complete(without:Claude.b)) == answer,"Claude: nothing that follows the message's end changes the reply")
        // The message's end without its blank line never arrived as an event: the reply was interrupted, as on Windows.
        for (dropped, what) in [(1,"its blank line"),(2,"its line end"),(6,"its last characters")] {
            let cutShort = readClaude([String(usual.joined().dropLast(dropped))],cut:SyntheticStream.uneven)
            try check(cutShort.failure == .interrupted && cutShort.texts.last == answer,
                      "Claude: a message's end that lacks \(what) is not an end: the reply is interrupted, and its text stays as it was")
        }
        let opened = [Claude.start,Claude.event("content_block_start",["index":0,"content_block":["type":"text","text":""]])]
        let huge = opened + [Claude.delta(String(repeating:"x",count:500_000),index:0),Claude.delta(String(repeating:"x",count:500_001),index:0)]
        let full = opened + [Claude.delta(String(repeating:"x",count:500_000),index:0),Claude.delta(String(repeating:"x",count:500_000),index:0)]
        try check(claudeFailure(huge) == .incomplete && claudeFailure(full) == .interrupted,"Claude: a text block of a million characters is read, and one character more is refused")
        try check(claudeFailure(opened + [Claude.delta(String(repeating:"x",count:1_048_577),index:0)]) == .incomplete,"Claude: one event over 1,048,576 bytes is refused")
        // The key, should the service ever send it back.
        let key = Claude.b
        func shownFor(_ text: String, without secret: String = key) -> String? {
            let read = readClaude(opened + [Claude.delta(text,index:0)],key:secret)
            return read.failure == .interrupted ? read.texts.last : nil
        }
        try check(shownFor("Your key is sk-ant-api03-fix") == "Your key is " && shownFor("It is sk-ant-a") == "It is ","Claude: an end that is a beginning of the key is held back")
        try check(shownFor("Ask about s") == "Ask about s" && shownFor("Ask about sk-ant-") == "Ask about sk-ant-",
                  "Claude: the seven characters that every key begins with are not held back, as on Windows: words that end in s are shown whole")
        try check(shownFor("Ask about skew") == "Ask about skew" && shownFor("α 🧪") == "α 🧪","Claude: text that does not end like the key is shown whole")
        try check(shownFor(" \n ") == "" && shownFor("text",without:"") == "text","Claude: text with no words is not shown, and nothing is held back for no key")
        let whole = readClaude(opened + [Claude.delta("The key is \(key), sorry.",index:0)],key:key)
        try check(whole.failure == .incomplete && whole.texts.allSatisfy { !$0.contains("fixtureB") },"Claude: the whole key in the text fails the reply, and none of it is shown")
    }

    // MARK: Work IQ's events

    typealias WorkIQ = FixtureHTTP
    static let prompt = "GUIDANCE for the assistant, long enough to pass sixty-four characters of prompt text.\n"
        + "Use the JSON as reference material. Answer currentQuestion.\n{\"currentQuestion\":\"ASK\"}"
    /// Reads a stream and gives the text after each piece, then the answer or the reason there is none.
    static func readWorkIQ(_ events: [String], cut: (Data) -> [Data] = SyntheticStream.byEvent,
                           conversation: String = "session-1") -> (texts: [String], answer: String?, failure: CopilotFailure?) {
        var reader = CopilotReplyStream(conversation:conversation,prompt:prompt), texts = [String]()
        do {
            for piece in cut(Data(events.joined().utf8)) { try reader.take(piece); texts.append(reader.text) }
            return (texts,try reader.finish(),nil)
        } catch { return (texts,nil,error as? CopilotFailure) }
    }
    static func workIQEventChecks() throws {
        let answer = "First paragraph with \(unicode).\n\n\(fence)r\nx <- c(1, 2, 3)\nmean(x)\n\(fence)\n\nLast line."
        let usual = WorkIQ.usual("session-1",prompt:prompt,answer:answer)
        let read = readWorkIQ(usual)
        try check(read.answer == answer && read.failure == nil,"Copilot: the answer is the last message of the last event, exactly")
        try check(grows(read.texts) && read.texts.allSatisfy { begins(answer,$0) } && read.texts.last == answer,
                  "Copilot: each update replaces the text so far, so nothing is shown twice")
        try check(Set(read.texts).count >= 4,"Copilot: the text grows update by update")
        let leaked = read.texts.contains { $0.contains("GUIDANCE") || $0.contains("currentQuestion") || $0.contains("turnCount") || $0.contains("data:") }
        try check(!leaked,"Copilot: the prompt that comes back in the last event, and the events themselves, are never text")
        for (name, cut) in [("one byte at a time",SyntheticStream.bytes),("unevenly",SyntheticStream.uneven),("whole",SyntheticStream.whole)] {
            let other = readWorkIQ(usual,cut:cut)
            try check(other.answer == answer && grows(other.texts),"Copilot: the same answer when the body arrives \(name)")
        }
        let appended = [WorkIQ.update("session-1","A"),WorkIQ.update("session-1","AB"),WorkIQ.update("session-1","ABC"),WorkIQ.last("session-1",prompt:prompt,"ABC")]
        try check(readWorkIQ(appended).texts == ["A","AB","ABC","ABC"] && readWorkIQ(appended).answer == "ABC","Copilot: three updates of A, AB, ABC show ABC, not AABABC")
        let rewritten = [WorkIQ.update("session-1","Hello wrld"),WorkIQ.update("session-1","Hello world."),WorkIQ.last("session-1",prompt:prompt,"Hello world.")]
        try check(readWorkIQ(rewritten).texts == ["Hello wrld","Hello world.","Hello world."],"Copilot: an update that changes earlier words replaces them")
        // The form on Microsoft's page: an id line and an event line before the data, with LF.
        let documented = usual.enumerated().map { "id: \($0.offset + 1)\nevent: message\n" + $0.element.replacingOccurrences(of:"\r\n",with:"\n") }
        try check(readWorkIQ(documented,cut:SyntheticStream.uneven).answer == answer,"Copilot: the form on Microsoft's page, with id and event lines, reads the same")
        // What is not a whole answer.
        let updates = Array(usual.dropLast())
        let partial = readWorkIQ(updates)
        try check(partial.answer == nil && partial.failure == .interrupted && partial.texts.last == answer,
                  "Copilot: a stream that ends on an update was interrupted, however much text it holds")
        try check(CopilotFailure.interrupted.localizedDescription == "The connection to Microsoft Copilot was lost before the reply was complete. Try again.",
                  "Copilot: an interrupted reply has Windows' sentence")
        try check(readWorkIQ([]).failure == .interrupted,"Copilot: a stream with no event at all was interrupted")
        func ending(_ change: (inout [String:Any]) -> Void) -> [String] {
            var value: [String:Any] = ["id":"session-1","turnCount":1,"displayName":"GUIDANCE",
                                       "messages":[WorkIQ.message(prompt,id:"q"),WorkIQ.message(answer,id:"a")]]
            change(&value)
            return updates + [WorkIQ.event(value)]
        }
        try check(readWorkIQ(ending { _ in }).answer == answer,"Copilot: an ending with the turn counted, the question and the answer is whole")
        // Each question has its own conversation and its turn is the first: any other count is refused where it comes.
        for (name, value, failure) in [("2",2 as Any,CopilotFailure.invalidReply),("a word","1",.invalidReply),("1.5",1.5,.invalidReply),
                                       ("0",0,.interrupted),("nothing",NSNull(),.interrupted)] {
            let read = readWorkIQ(ending { $0["turnCount"] = value })
            try check(read.answer == nil && read.failure == failure,"Copilot: a last event whose turn count is \(name) is no answer (\(failure))")
        }
        try check(readWorkIQ(ending { $0["turnCount"] = nil }).failure == .interrupted,"Copilot: a last event with no turn count leaves the reply interrupted")
        let second = [WorkIQ.update("session-1","Shown"),WorkIQ.event(["id":"session-1","turnCount":2,"messages":[WorkIQ.message("PRIVATE_SECOND",id:"a")]])]
        try check(readWorkIQ(second).failure == .invalidReply && readWorkIQ(second).texts == ["Shown"],"Copilot: an update of a second turn ends the reply there, and its text is not shown")
        let afterEnd = usual + [WorkIQ.update("session-1","More")]
        try check(readWorkIQ(afterEnd).failure == .interrupted,"Copilot: an update after the closing event leaves the reply interrupted, as on Windows")
        try check(readWorkIQ(ending { $0["messages"] = [WorkIQ.message(answer,id:"a")] }).failure == .invalidReply,"Copilot: a last event with one message is no answer")
        try check(readWorkIQ(ending { $0["messages"] = [WorkIQ.message(prompt,id:"q"),WorkIQ.message(prompt,id:"a")] }).failure == .invalidReply,
                  "Copilot: the question come back as the last message is no answer")
        let echoed = String(prompt.prefix(64)) + " and then words of its own"
        try check(readWorkIQ(ending { $0["messages"] = [WorkIQ.message(prompt,id:"q"),WorkIQ.message(echoed,id:"a")] }).failure == .invalidReply,
                  "Copilot: a last message that begins as the prompt does is no answer")
        try check(readWorkIQ(ending { $0["messages"] = [WorkIQ.message(prompt,id:"q"),WorkIQ.message(" \n",id:"a")] }).failure == .invalidReply,
                  "Copilot: an answer with no words is no answer")
        try check(readWorkIQ(ending { $0["messages"] = nil }).failure == .invalidReply,"Copilot: a last event with no messages is no answer")
        // The prompt on its way back.
        let half = String(prompt.prefix(prompt.count / 2))
        let echo = [WorkIQ.update("session-1","G"),WorkIQ.update("session-1",half),WorkIQ.update("session-1",prompt),WorkIQ.update("session-1",echoed),
                    WorkIQ.update("session-1","Go"),WorkIQ.update("session-1","Good question."),WorkIQ.last("session-1",prompt:prompt,"Good question.")]
        let echoRead = readWorkIQ(echo)
        try check(echoRead.texts == ["","","","","Go","Good question.","Good question."] && echoRead.answer == "Good question.",
                  "Copilot: text that is the prompt so far, the whole prompt or the prompt with more after it is never shown")
        try check(readWorkIQ(usual,conversation:"session-2").failure == .invalidReply && readWorkIQ(usual,conversation:"session-2").texts.isEmpty,
                  "Copilot: an event for another conversation ends the reply and shows nothing")
        try check(readWorkIQ(["data: {\"turnCount\":0,\"messages\":[]}\r\n\r\n"]).failure == .invalidReply,"Copilot: an event that names no conversation is refused")
        try check(readWorkIQ(["data: {\"id\":\"session-1\",\r\n\r\n"]).failure == .invalidReply && readWorkIQ(["data: [1]\r\n\r\n"]).failure == .invalidReply,
                  "Copilot: data that is not a whole conversation object is refused")
        let emptied = [WorkIQ.update("session-1","Kept"),WorkIQ.update("session-1","")]
        try check(readWorkIQ(emptied).texts == ["Kept","Kept"],"Copilot: an update with no text leaves the text as it was")
        // Cut by bytes: Swift counts a CRLF as one character.
        func chopped(_ bytes: Int) -> String { String(decoding:Data(usual.joined().utf8).dropLast(bytes),as:UTF8.self) }
        // The closing event without its blank line never arrived as an event: the reply was interrupted, as on Windows.
        let shownLast = readWorkIQ(usual).texts.dropLast().last ?? ""
        for (dropped, what) in [(2,"its blank line"),(4,"its line end"),(9,"its last characters")] {
            let cutShort = readWorkIQ([chopped(dropped)],cut:SyntheticStream.uneven)
            let interrupted = cutShort.answer == nil && cutShort.failure == .interrupted
            try check(interrupted && cutShort.texts.last == shownLast && !shownLast.isEmpty,
                      "Copilot: a closing event that lacks \(what) is no answer: the reply is interrupted, and its text stays as it was")
        }
        let huge = readWorkIQ([WorkIQ.update("session-1",String(repeating:"x",count:4_194_304))])
        try check(huge.failure == .invalidReply && huge.texts.isEmpty,"Copilot: one event over 4,194,304 bytes is refused")
    }

    // MARK: The network layer

    static func transportChecks() async throws {
        let network = AIProviderNetwork(provider:.claude,local:[StreamStub.self])
        var request = URLRequest(url:URL(string:"https://api.anthropic.com/v1/messages")!)
        request.httpMethod = "POST"
        request.httpBody = Data("{}".utf8)
        func part(_ text: String, _ after: TimeInterval) -> (after: TimeInterval, bytes: Data) { (after:after,bytes:Data(text.utf8)) }
        // Each part reaches the reader while the rest is still to come.
        StreamStub.prepare(.init(parts:[part("data: one\n\n",0.05),part("data: two\n\n",0.5),part("data: three\n\n",0.5)]))
        var arrivals = [(at: Date, data: Data)](), dispatched = 0
        let ended = try await network.stream(request,dispatched:{ dispatched += 1 }) { data in
            arrivals.append((Date(),data))
            return false
        }
        var seen = StreamStub.seen
        try check(ended == nil && dispatched == 1 && seen.started == 1,"network: a stream of events is read to its end, from one request")
        try check(arrivals.map(\.data).reduce(Data(),+) == Data("data: one\n\ndata: two\n\ndata: three\n\n".utf8),"network: the parts arrive whole and in order")
        let first = arrivals.count == 3 && seen.sent.count == 3 && arrivals[0].at < seen.sent[1] && arrivals[1].at < seen.sent[2]
        try check(first,"network: each part reaches the reader before the next one is sent, so text can be shown before the reply is complete")
        // A reader that has all it needs ends the request.
        StreamStub.prepare(.init(parts:[part("a",0.05),part("b",1.2),part("c",0.2)]))
        var count = 0
        var began = Date()
        let early = try await network.stream(request,dispatched:{}) { _ in count += 1; return true }
        let took = Date().timeIntervalSince(began)
        try await wait("the request to end") { StreamStub.seen.stopped != nil }
        try await Task.sleep(nanoseconds:1_600_000_000)   // longer than the rest would have taken
        let once: Bool = early == nil && count == 1, noMore: Bool = StreamStub.seen.sent.count == 1
        try check(once && took < 1 && noMore,"network: when the reader needs no more the request ends, and the rest is never sent")
        // What is not a stream of events comes back whole, with its status.
        StreamStub.prepare(.init(type:"application/json",parts:[part("{\"a\":",0.02),part("1}",0.05)]))
        var pieces = 0
        let whole = try await network.stream(request,dispatched:{}) { _ in pieces += 1; return false }
        try check(whole?.0 == 200 && whole?.1 == Data("{\"a\":1}".utf8) && pieces == 0,"network: a reply that is not a stream of events comes back whole")
        StreamStub.prepare(.init(status:529,parts:[part("data: PRIVATE\n\n",0.02)]))
        let busy = try await network.stream(request,dispatched:{}) { _ in pieces += 1; return false }
        try check(busy?.0 == 529 && busy?.1 == Data("data: PRIVATE\n\n".utf8) && pieces == 0,"network: an error status is never read as a stream, whatever type it claims")
        // Such a reply is judged by its status. Its body only refines that: one too large, or cut short, counts as none.
        StreamStub.prepare(.init(status:529,type:"application/json",parts:[(after:0.02,bytes:Data(repeating:0x20,count:1_048_577))]))
        let large = try await network.stream(request,dispatched:{}) { _ in pieces += 1; return false }
        try check(large?.0 == 529 && large?.1.isEmpty == true && pieces == 0,"network: a reply that is not a stream and is over 1,048,576 bytes keeps its status and counts as having no body")
        StreamStub.prepare(.init(status:503,type:"application/json",parts:[part("{\"error\":",0.02)],failure:.networkConnectionLost))
        let cutShort = try await network.stream(request,dispatched:{}) { _ in pieces += 1; return false }
        try check(cutShort?.0 == 503 && cutShort?.1.isEmpty == true && pieces == 0,"network: a reply that is not a stream and is cut short keeps its status and counts as having no body")
        // Stop.
        StreamStub.prepare(.init(parts:[part("data: one\n\n",0.05),part("data: late\n\n",1.2),part("data: later\n\n",0.2)]))
        var got = [Data]()
        let asking = Task { @MainActor in try await network.stream(request,dispatched:{}) { data in got.append(data); return false } }
        try await wait("the first part") { !got.isEmpty }
        began = Date()
        asking.cancel()
        do { _ = try await asking.value; try check(false,"network: Stop ends the request") }
        catch is CancellationError {
            let stopping: Double = Date().timeIntervalSince(began)
            let milliseconds: Int = Int(stopping * 1000)
            try check(stopping < 1,"network: Stop ends the request at once (\(milliseconds) ms)")
        }
        try await Task.sleep(nanoseconds:1_600_000_000)   // longer than the rest would have taken
        seen = StreamStub.seen
        try check(got.count == 1 && seen.sent.count == 1 && seen.stopped != nil,"network: nothing is sent or read after Stop")
        // Failures part-way. The failure is sent once the part has reached the reader. A failure that follows its data at
        // once can overtake it inside the system's own layer: on the hosted macOS 15 runner the failure then came alone.
        // What is checked here is the name the failure is given after text has come.
        for (code, failure) in [(URLError.Code.networkConnectionLost,CopilotFailure.interrupted),(.timedOut,.timeout)] {
            StreamStub.prepare(.init(parts:[part("data: one\n\n",0.05)],failure:code,heldEnd:true))
            got = []
            let failing = Task { @MainActor in try await network.stream(request,dispatched:{}) { data in got.append(data); return false } }
            try await wait("the part before the failure") { !got.isEmpty }
            StreamStub.letEnd()
            do { _ = try await failing.value; try check(false,"network: a failure part-way is a failure") }
            catch let error as CopilotFailure {
                let named: Bool = error == failure
                let once: Bool = got.count == 1
                try check(named && once,"network: a stream that fails part-way (\(code.rawValue)) is \(failure), after the part that came")
            }
        }
        // A service that was never reached is another matter from a reply that was lost on its way.
        for (code, failure) in [(URLError.Code.cannotConnectToHost,CopilotFailure.connection),(.timedOut,.timeout)] {
            StreamStub.prepare(.init(failure:code,unreached:true))
            do { _ = try await network.stream(request,dispatched:{}) { _ in false }; try check(false,"network: a failure before any reply is a failure") }
            catch let error as CopilotFailure { try check(error == failure,"network: a request that fails before any reply (\(code.rawValue)) is \(failure)") }
        }
        struct Refused: Error {}
        StreamStub.prepare(.init(parts:[part("a",0.05),part("b",1.2)]))
        do { _ = try await network.stream(request,dispatched:{}) { _ in throw Refused() }; try check(false,"network: a reader's refusal ends the request") }
        catch is Refused {
            try await wait("the request to end") { StreamStub.seen.stopped != nil }
            try await Task.sleep(nanoseconds:1_400_000_000)   // longer than the rest would have taken
            try check(StreamStub.seen.sent.count == 1,"network: a reader that refuses a part ends the request, and the rest is never sent")
        }
        // Only the provider's own address, over https.
        for address in ["https://example.invalid/v1/messages","http://api.anthropic.com/v1/messages","https://api.anthropic.com:8443/v1/messages","https://workiq.svc.cloud.microsoft/rest/conversations"] {
            var other = request
            other.url = URL(string:address)
            StreamStub.prepare(.init(parts:[part("data: one\n\n",0.02)]))
            var sent = 0
            do { _ = try await network.stream(other,dispatched:{ sent += 1 }) { _ in false }; try check(false,"network: another address is refused") }
            catch CopilotFailure.connection { try check(StreamStub.seen.started == 0 && sent == 0,"network: Claude's layer sends nothing to \(address)") }
        }
        // Many small parts are joined, in order, and none is lost.
        let many = (0..<400).map { part("data: \($0)\n\n",0) }
        StreamStub.prepare(.init(parts:many))
        got = []
        _ = try await network.stream(request,dispatched:{}) { data in got.append(data); return false }
        try check(got.reduce(Data(),+) == many.map(\.bytes).reduce(Data(),+) && got.count <= 400,"network: 400 parts sent at once arrive complete and in order (\(got.count) reads)")
        // The two readers on the real layer, with bodies in the forms the services send.
        let answer = "Streamed through the network layer with \(unicode).\n\n\(fence)r\nmean(c(1, 2, 3))\n\(fence)\n\nDone."
        func delayed(_ events: [String]) -> [(after: TimeInterval, bytes: Data)] {
            SyntheticStream.pieces(Data(events.joined().utf8),sizes:[211,7,509,64]).map { (after:0.06,bytes:$0) }
        }
        StreamStub.prepare(.init(parts:delayed(claudeEvents(answer))))
        var claude = ClaudeReplyStream(), texts = [String](), firstText: Date?
        _ = try await network.stream(request,dispatched:{}) { data in
            let done = try claude.take(data)
            let text = try claude.shown(without:Claude.b)
            if firstText == nil, !text.isEmpty { firstText = Date() }
            texts.append(text)
            return done
        }
        seen = StreamStub.seen
        try check(try claude.complete(without:Claude.b) == answer && grows(texts),"network: Claude's stream through the real layer gives the reply exactly")
        var readEarly = false
        if let first = firstText, let last = seen.sent.last { readEarly = seen.sent.count > 3 && first < last }
        try check(readEarly,"network: Claude's text is read before the last part is sent")
        let microsoft = AIProviderNetwork(provider:.copilot,local:[StreamStub.self])
        var chat = URLRequest(url:URL(string:"https://workiq.svc.cloud.microsoft/rest/conversations/session-1/chatOverStream")!)
        chat.httpMethod = "POST"
        chat.httpBody = Data("{}".utf8)
        StreamStub.prepare(.init(parts:delayed(WorkIQ.usual("session-1",prompt:prompt,answer:answer))))
        var copilot = CopilotReplyStream(conversation:"session-1",prompt:prompt)
        texts = []
        firstText = nil
        _ = try await microsoft.stream(chat,dispatched:{}) { data in
            try copilot.take(data)
            if firstText == nil, !copilot.text.isEmpty { firstText = Date() }
            texts.append(copilot.text)
            return false
        }
        seen = StreamStub.seen
        try check(try copilot.finish() == answer && grows(texts),"network: Work IQ's stream through the real layer gives the answer exactly")
        readEarly = false
        if let first = firstText, let last = seen.sent.last { readEarly = first < last }
        try check(readEarly,"network: Copilot's text is read before the last part is sent")
        StreamStub.prepare(.init(parts:[part("data: one\n\n",0.02)]))
        do { _ = try await microsoft.stream(request,dispatched:{}) { _ in false }; try check(false,"network: Copilot's layer refuses Claude's address") }
        catch CopilotFailure.connection { try check(StreamStub.seen.started == 0,"network: Copilot's layer sends nothing to Claude's address") }
    }

    // MARK: The two clients

    /// What a pane was given while a reply came, and what the stream had sent when each update arrived.
    @MainActor final class Shown {
        var updates = [String]()
        /// The piece the stream had reached when each update came.
        var at = [Int]()
        let gate = StreamGate()
        var handler: ChatGPTTutor.ProgressHandler { { text in self.updates.append(text); self.at.append(self.gate.reached) } }
        func clear() { updates = []; at = []; gate.reset() }
        func contains(_ words: String...) -> Bool { updates.contains { text in words.contains { text.contains($0) } } }
    }
    static func long(_ paragraphs: Int) -> String {
        (1...paragraphs).map { "Paragraph \($0): \(unicode) and plain words to make the reply long enough to scroll." }.joined(separator:"\n\n")
    }

    static func claudeClientChecks() async throws {
        let store = ClaudeTestStore(), service = Claude()
        var allowed = true
        let client = ClaudeClient(store:store,http:service,secret:Data(repeating:11,count:32),permitted:{ allowed })
        try await client.verify(Claude.b)
        guard let recipient = client.recipient else { throw ClaudeFailure.changed }
        let shown = Shown()
        var deliveries = 0, refusal: String?
        var context = ApprovedAIContext(delivered:{ deliveries += 1 })
        context.check = { if let refusal { throw ChatGPTTutor.Failure(message:refusal) } }
        service.beforePiece = { await shown.gate.pass($0) }
        func ask() async throws -> String {
            shown.clear()
            return try await client.ask(expected:recipient,context:context,prompt:("GUIDANCE_WORDS","{\"currentQuestion\":\"QUESTION_WORDS\"}"),progress:shown.handler).text
        }
        func failure(_ run: () async throws -> String) async -> Error? {
            do { _ = try await run(); return nil } catch { return error }
        }
        // The usual stream, cut unevenly through lines, events and characters.
        let answer = "Opening with \(unicode).\n\n\(fence)r\nx <- c(1, 2, 3)\nmean(x)\n\(fence)\n\n" + long(40)
        service.response = answer
        var reply = try await ask()
        try check(reply == answer && shown.updates.last == answer,"Claude client: the reply and the last update are the stream's text, exactly (\(answer.utf8.count) bytes)")
        try check(grows(shown.updates) && shown.updates.count > 20,"Claude client: \(shown.updates.count) updates, each the whole text so far and none repeated")
        let pieces = shown.gate.reached
        try check(shown.at.first! < pieces / 2,"Claude client: the first text is shown before half of the stream has come (piece \(shown.at.first!) of \(pieces))")
        try check(!shown.contains("PRIVATE_THOUGHT","PRIVATE_SIGNATURE","content_block","message_start","GUIDANCE_WORDS","QUESTION_WORDS","\u{FFFD}"),
                  "Claude client: no update holds thinking, a signature, an event, the prompt or half a character")
        try check(service.messages.last?["stream"] as? Bool == true && deliveries == 1,"Claude client: the question asks for a stream, and is counted as sent once")
        for (name, cut) in [("one byte at a time",SyntheticStream.bytes),("one event at a time",SyntheticStream.byEvent),("whole",SyntheticStream.whole)] {
            service.cut = cut
            service.response = "Short reply with \(unicode)."
            reply = try await ask()
            try check(reply == service.response && grows(shown.updates) && !shown.contains("\u{FFFD}"),"Claude client: the same reply when the stream arrives \(name)")
        }
        service.cut = SyntheticStream.byEvent
        // The key, should Claude send it back.
        let tail = "sk-ant-api03-fix"
        service.events = [Claude.start,Claude.event("content_block_start",["index":0,"content_block":["type":"text","text":""]]),
                          Claude.delta("Your key begins sk-",index:0),Claude.delta("ant-api03-fix",index:0),Claude.delta(" and no more.",index:0),
                          Claude.event("content_block_stop",["index":0])] + Claude.end("end_turn")
        reply = try await ask()
        // As on Windows: the three characters are shown, then held back with what follows them until that turns out not to
        // be the key.
        try check(reply == "Your key begins \(tail) and no more." && shown.updates == ["Your key begins sk-","Your key begins ","Your key begins \(tail) and no more."],
                  "Claude client: an end that could be the beginning of the key waits, and is shown when it turns out not to be")
        service.events = [Claude.start,Claude.event("content_block_start",["index":0,"content_block":["type":"text","text":""]]),
                          Claude.delta("Here it is: sk-ant-api03-",index:0),Claude.delta(String(Claude.b.dropFirst(13)),index:0),Claude.delta(" as asked.",index:0),
                          Claude.event("content_block_stop",["index":0])] + Claude.end("end_turn")
        var error = await failure(ask)
        try check(error as? ClaudeFailure == .incomplete && shown.updates == ["Here it is: "],"Claude client: a reply that holds the whole key fails, and no part of the key is shown")
        // Replies that do not end as a reply should.
        service.events = nil
        service.response = "Partial words before the limit."
        service.reason = "max_tokens"
        error = await failure(ask)
        try check(error as? ClaudeFailure == .limit && shown.updates.last?.hasPrefix("Partial words") == true && !shown.updates.contains(""),
                  "Claude client: a reply cut at the limit fails with its reason, and the text shown is left for the pane to keep as incomplete")
        service.reason = "refusal"
        error = await failure(ask)
        try check(error as? ClaudeFailure == .refused && shown.updates.count > 1 && shown.updates.last == "","Claude client: a reply Claude declined is withdrawn from view")
        service.reason = "end_turn"
        let usual = service.usual
        service.events = Array(usual.prefix(9)) + [Claude.event("error",["error":["type":"overloaded_error","message":"PRIVATE_CLAUDE_DETAIL"]])]
        error = await failure(ask)
        try check(error as? ClaudeFailure == .busy && !shown.updates.isEmpty && error?.localizedDescription.contains("PRIVATE") == false,
                  "Claude client: an error event after text fails the reply with the service's own words left out")
        service.events = Array(usual.prefix(9))
        error = await failure(ask)
        try check(error as? ClaudeFailure == .interrupted && !shown.updates.isEmpty,"Claude client: a stream that ends early was interrupted, after the text that came")
        service.events = nil
        service.whole = try JSONSerialization.data(withJSONObject:["type":"message","role":"assistant","stop_reason":"end_turn","content":[["type":"text","text":"NOT_A_STREAM"]]])
        error = await failure(ask)
        try check(error as? ClaudeFailure == .incomplete && shown.updates.isEmpty,"Claude client: an answer that is not a stream is not taken as a reply")
        service.whole = nil
        service.beforePiece = { index in
            await shown.gate.pass(index)
            if index == 9 { throw CopilotFailure.interrupted }
        }
        error = await failure(ask)
        try check(error as? ClaudeFailure == .interrupted && !shown.updates.isEmpty,"Claude client: a connection lost part-way is an interrupted reply, after the text that came")
        service.beforePiece = { _ in throw CopilotFailure.connection }
        error = await failure(ask)
        try check(error as? ClaudeFailure == .connection && shown.updates.isEmpty,"Claude client: a service that was never reached is out of reach, not an interrupted reply")
        service.beforePiece = { await shown.gate.pass($0) }
        // Stop, with a network layer that behaves and with one that goes on handing pieces over.
        service.response = long(6)
        for late in [false,true] {
            service.late = late
            shown.gate.stopsWaiting = !late
            shown.gate.limit = 10
            SyntheticStream.afterStop = 0
            shown.clear()   // before the question starts, so that the wait below sees this stream and not the last one
            let asking = Task { @MainActor in try await ask() }
            try await wait("a stream held part-way") { shown.gate.reached == 10 && !shown.updates.isEmpty }
            let before = shown.updates
            let began = Date()
            client.cancelReply()
            if late { shown.gate.open() }
            do { _ = try await asking.value; try check(false,"Claude client: Stop ends the reply") }
            catch is CancellationError {
                let quick = Date().timeIntervalSince(began) < 1
                let unchanged: Bool = shown.updates == before, handed: Int = SyntheticStream.afterStop
                var message = "Claude client: Stop ends the reply at once, with the text as it stood"
                if late { message = "Claude client: \(handed) pieces handed over after Stop change nothing" }
                try check(quick && unchanged && (!late || handed > 5),message)
            }
            shown.gate.open()
        }
        service.late = false
        shown.gate.stopsWaiting = true
        // A change of key, of policy or of the documents while the reply comes.
        func changing(_ what: String, _ change: @escaping () -> Void, expect: (Error?) -> Bool) async throws {
            service.late = true          // even a layer that hands the rest over
            service.beforePiece = { index in
                if index == 10 { change() }
                await shown.gate.pass(index)
            }
            let error = await failure(ask)
            let after = shown.at.filter { $0 >= 10 }
            try check(expect(error) && !shown.updates.isEmpty && after.isEmpty,"Claude client: \(what) while the reply comes stops it there, and nothing later is shown")
            service.late = false
        }
        try await changing("a refusal from the pane's own check of its documents",{ refusal = "The worksheet changed." }) {
            ($0 as? ChatGPTTutor.Failure)?.message == "The worksheet changed."
        }
        refusal = nil
        try await changing("a policy that no longer allows Claude",{ allowed = false }) { ($0 as? AIRecipientChanged)?.sent == true }
        allowed = true
        try await client.verify()
        let saved = store.value
        try await changing("another key saved by a second window",{ store.value = ClaudeCredential(key:Claude.a,model:"claude-sonnet-new") }) { ($0 as? AIRecipientChanged)?.sent == true }
        store.value = saved
    }

    static func copilotClientChecks() async throws {
        let config = CopilotRegistration.organisation
        let store = FixtureCredentials(), mock = WorkIQ()
        var permitted = true
        let client = CopilotClient(registration:config,secret:Data(repeating:7,count:32),credentials:store,http:mock,permitted:{ permitted })
        store.items[config.key] = CopilotGrant(user:mock.user,refresh:"first")
        try await client.refreshAccount()
        guard let recipient = client.recipient else { throw CopilotFailure.invalidAccount }
        let body = try CopilotClient.body(question:"QUESTION_WORDS",purpose:.worksheet,messages:[["role":"user","text":"QUESTION_WORDS"]],
                                          instructions:"GUIDANCE_WORDS",reference:"",notes:[],snapshots:[])
        let shown = Shown()
        var deliveries = 0, refusal: String?
        var context = ApprovedAIContext(delivered:{ deliveries += 1 })
        context.check = { if let refusal { throw ChatGPTTutor.Failure(message:refusal) } }
        mock.beforePiece = { await shown.gate.pass($0) }
        func ask() async throws -> String {
            shown.clear()
            return try await client.ask(expected:recipient,question:"QUESTION_WORDS",body:body,context:context,progress:shown.handler)
        }
        func failure(_ run: () async throws -> String) async -> Error? {
            do { _ = try await run(); return nil } catch { return error }
        }
        // The usual stream: every update repeats the text so far, cut unevenly through lines, events and characters.
        let answer = "Opening with \(unicode).\n\n\(fence)r\nx <- c(1, 2, 3)\nmean(x)\n\(fence)\n\n" + long(40)
        mock.events = { id, prompt in
            var so = "", out = [String]()
            for part in SyntheticStream.parts(answer,of:97) { so += part; out.append(WorkIQ.update(id,so)) }
            return out + [WorkIQ.last(id,prompt:prompt,answer)]
        }
        var reply = try await ask()
        let sentBytes = mock.events!("session-1",mock.latest).joined().utf8.count
        try check(reply == answer && shown.updates.last == answer,"Copilot client: the answer and the last update are the stream's text, exactly (\(answer.utf8.count) bytes from a stream of \(sentBytes))")
        try check(grows(shown.updates) && shown.updates.count > 20,"Copilot client: \(shown.updates.count) updates, each the whole text so far and none repeated")
        let pieces = shown.gate.reached
        try check(shown.at.first! < pieces / 2,"Copilot client: the first text is shown before half of the stream has come (piece \(shown.at.first!) of \(pieces))")
        try check(!shown.contains("GUIDANCE_WORDS","QUESTION_WORDS","currentQuestion","turnCount","@odata","\u{FFFD}"),
                  "Copilot client: no update holds the prompt, an event or half a character")
        try check(mock.requests.last?.url?.path == "/rest/conversations/session-\(mock.opened)/chatOverStream" && deliveries == 1,
                  "Copilot client: the question goes to chatOverStream, and is counted as sent once")
        mock.events = nil
        for (name, cut) in [("one byte at a time",SyntheticStream.bytes),("one event at a time",SyntheticStream.byEvent),("whole",SyntheticStream.whole)] {
            mock.cut = cut
            mock.nextAnswer = "Short answer with \(unicode), repeated in every update."
            reply = try await ask()
            try check(reply.hasPrefix("Short answer") && grows(shown.updates) && !shown.contains("\u{FFFD}"),"Copilot client: the same answer when the stream arrives \(name)")
        }
        mock.cut = SyntheticStream.byEvent
        // The prompt on its way back: what was sent, the guidance and the material with the question.
        mock.events = { id, prompt in
            [WorkIQ.update(id,String(prompt.prefix(30))),WorkIQ.update(id,prompt),WorkIQ.update(id,prompt + "\nAnd more."),
             WorkIQ.update(id,"A real"),WorkIQ.update(id,"A real answer."),WorkIQ.last(id,prompt:prompt,"A real answer.")]
        }
        reply = try await ask()
        try check(reply == "A real answer." && shown.updates == ["A real","A real answer."],"Copilot client: the prompt coming back is never shown as an answer")
        // Replies that do not end as an answer should.
        mock.events = { id, prompt in [WorkIQ.update(id,"Partial"),WorkIQ.update(id,"Partial words")] }
        var error = await failure(ask)
        try check(error as? CopilotFailure == .interrupted && shown.updates == ["Partial","Partial words"],
                  "Copilot client: a stream that ends on an update was interrupted, and the text shown is left for the pane to keep as incomplete")
        mock.events = { id, prompt in [WorkIQ.update(id,"Partial"),WorkIQ.last(id,prompt:prompt,"Partial words",turns:2)] }
        error = await failure(ask)
        try check(error as? CopilotFailure == .invalidReply,"Copilot client: a last event that counts two turns is not an answer")
        mock.events = { id, prompt in [WorkIQ.update("another-session","PRIVATE_OTHER")] }
        error = await failure(ask)
        try check(error as? CopilotFailure == .invalidReply && shown.updates.isEmpty,"Copilot client: an event for another conversation fails the reply and shows nothing")
        mock.events = { id, prompt in [WorkIQ.last(id,prompt:prompt,prompt)] }
        error = await failure(ask)
        try check(error as? CopilotFailure == .invalidReply && shown.updates.isEmpty,"Copilot client: the prompt as the whole answer is not an answer")
        mock.events = nil
        mock.whole = try JSONSerialization.data(withJSONObject:["id":"session-1","turnCount":1,"messages":[WorkIQ.message("Q",id:"q"),WorkIQ.message("NOT_A_STREAM",id:"a")]])
        error = await failure(ask)
        try check(error as? CopilotFailure == .invalidReply && shown.updates.isEmpty,"Copilot client: an answer that is not a stream is not taken as an answer")
        mock.whole = nil
        mock.nextAnswer = long(6)
        mock.beforePiece = { index in
            await shown.gate.pass(index)
            if index == 3 { throw CopilotFailure.interrupted }
        }
        error = await failure(ask)
        try check(error as? CopilotFailure == .interrupted && !shown.updates.isEmpty,"Copilot client: a connection lost part-way is an interrupted reply, after the text that came")
        mock.beforePiece = { await shown.gate.pass($0) }
        for (status, reason) in [(403,CopilotFailure.denied),(429,.busy),(500,.unavailable)] {
            mock.chatStatus = status
            error = await failure(ask)
            try check(error as? CopilotFailure == reason && shown.updates.isEmpty,"Copilot client: HTTP \(status) is \(reason), and nothing of its body is shown")
        }
        mock.chatStatus = 200
        // Stop, with a network layer that behaves and with one that goes on handing pieces over.
        for late in [false,true] {
            mock.late = late
            mock.answer = { long(12) }
            shown.gate.stopsWaiting = !late
            shown.gate.limit = 3
            SyntheticStream.afterStop = 0
            shown.clear()   // before the question starts, so that the wait below sees this stream and not the last one
            let asking = Task { @MainActor in try await ask() }
            try await wait("a stream held part-way") { shown.gate.reached == 3 && !shown.updates.isEmpty }
            let before = shown.updates
            let began = Date()
            client.cancelReply()
            if late { shown.gate.open() }
            do { _ = try await asking.value; try check(false,"Copilot client: Stop ends the reply") }
            catch is CancellationError {
                let quick = Date().timeIntervalSince(began) < 1
                let unchanged: Bool = shown.updates == before, handed: Int = SyntheticStream.afterStop
                var message = "Copilot client: Stop ends the reply at once, with the text as it stood"
                if late { message = "Copilot client: \(handed) pieces handed over after Stop change nothing" }
                try check(quick && unchanged && (!late || handed > 2),message)
            }
            shown.gate.open()
        }
        mock.late = false
        shown.gate.stopsWaiting = true
        // A change of sign-in, of policy or of the documents while the reply comes.
        func changing(_ what: String, _ change: @escaping () -> Void, expect: (Error?) -> Bool) async throws {
            mock.late = true          // even a layer that hands the rest over
            mock.beforePiece = { index in
                if index == 3 { change() }
                await shown.gate.pass(index)
            }
            let error = await failure(ask)
            let after = shown.at.filter { $0 >= 3 }
            try check(expect(error) && !shown.updates.isEmpty && after.isEmpty,"Copilot client: \(what) while the reply comes stops it there, and nothing later is shown")
            mock.late = false
        }
        try await changing("a refusal from the pane's own check of its documents",{ refusal = "The worksheet changed." }) {
            ($0 as? ChatGPTTutor.Failure)?.message == "The worksheet changed."
        }
        refusal = nil
        try await changing("a policy that no longer allows Copilot",{ permitted = false }) { ($0 as? AIRecipientChanged)?.sent == true }
        permitted = true
        try await client.refreshAccount()
        let other = CopilotGrant(user:"00000000-0000-4000-9000-000000000002",refresh:"other")
        try await changing("another person's sign-in from a second window",{ store.items[config.key] = other }) { ($0 as? AIRecipientChanged)?.sent == true }
    }

    // MARK: The rendered app

    /// How a synthetic reply ends: whole, or after one of its steps with the stream cut, failed, at the limit or declined.
    enum Ending { case whole, cut(Int), failed(Int), limit(Int), refused(Int) }

    /// One provider, as the checks of the rendered app drive it.
    @MainActor final class Service {
        let name: String
        let gate = StreamGate()
        init(_ name: String) { self.name = name }
        /// Makes the next reply from these steps, each sent a few characters at a time, with one event for each piece that
        /// arrives. Answers, for each step, how many events have come when the step is complete.
        var prepare: (_ steps: [String], _ ending: Ending, _ size: Int) -> [Int] = { _, _, _ in [] }
        var late: (Bool) -> Void = { _ in }
        /// No stream is on its way.
        var idle: () -> Bool = { true }
        var connect: () async throws -> Void = {}
        /// A second window puts another account in this one's place.
        var replaceAccount: () -> Void = {}
        /// Words of the sentence for a failed connection or a busy service.
        var failureWords = ""
        func hold(_ events: Int, late isLate: Bool = false) {
            gate.reset()
            gate.stopsWaiting = !isLate
            late(isLate)
            gate.limit = events
        }
    }

    /// One place where a reply is shown: Worksheet AI Assist, Script AI, Report AI or Learning.
    @MainActor final class Surface {
        let name: String
        let dock: Bool
        init(_ name: String, dock: Bool) { self.name = name; self.dock = dock }
        var ask: (String) async throws -> Void = { _ in }
        var busy: () -> Bool = { false }
        var stop: () async throws -> Void = {}
        var page: (String) async -> Any? = { _ in nil }
        /// The saved conversation: each row's role, its text and, in the dock, whether a reply was left incomplete.
        var rows: () -> [[String:String]] = { [] }
        var notice: () async -> String = { "" }
        /// A reply shows as on its way, with Stop, as a ChatGPT reply does.
        var replying: () async -> Bool = { false }
        var fresh: () async throws -> Void = {}
        /// Everything written in the conversation, folded code included.
        func text() async -> String { await page("document.getElementById('messages').textContent") as? String ?? "" }
        func flag(_ script: String) async -> Bool { await page(script) as? Bool == true }
        func number(_ script: String) async -> Double { (await page(script) as? NSNumber)?.doubleValue ?? -1 }
        var lastReply: [String:String]? { rows().last { $0["role"] == "assistant" } }
        /// The page, for a picture of it.
        var web: () -> WKWebView? = { nil }
        /// Keeps a picture of the conversation as it stands, where the run was given a folder for pictures.
        func keep(_ name: String) async {
            guard let folder = ProcessInfo.processInfo.environment["STATSDIRECT_TEST_RENDER_DIR"], let web = web() else { return }
            // A picture shows the last frame WebKit drew, so let it draw the page as the script has just left it.
            try? await Task.sleep(nanoseconds:250_000_000)
            guard let picture = try? await web.takeSnapshot(configuration:nil), let tiff = picture.tiffRepresentation,
                  let png = NSBitmapImageRep(data:tiff)?.representation(using:.png,properties:[:]) else { return }
            let file = name.lowercased().replacingOccurrences(of:" ",with:"-") + ".png"
            try? png.write(to:URL(fileURLWithPath:folder).appendingPathComponent(file))
        }
    }

    static let stoppedMark = "[Reply stopped before completion.]"
    static let leaks = ["PRIVATE_THOUGHT","PRIVATE_SIGNATURE","content_block","text_delta","message_start","turnCount","@odata","currentQuestion","approvedSnapshots"]
    static func leaked(_ text: String) -> Bool { leaks.contains { text.contains($0) } }
    /// A reply in four steps, with words that belong to this one question: the opening, an R block's first line, the rest
    /// of the block with its closing fence, and the closing words.
    static func steps(_ tag: String) -> [String] {
        ["HEAD_\(tag) first words with \(unicode).\n\n","\(fence)r\nvalue_\(tag) <- 41\n","mean_\(tag) <- mean(c(26, 53, 68))\n\(fence)\n\n","TAIL_\(tag) closing words."]
    }
    static let lastArticle = "[...document.querySelectorAll('#messages article.assistant')].pop()"
    /// The reply still coming: its R code folded and shut, and every code button off.
    static let foldedAndOff = """
        (()=>{const last=\(lastArticle);if(!last)return false;
        const folds=[...last.querySelectorAll('details[data-r-block]')];
        const buttons=[...last.querySelectorAll('button[data-code],button[data-reply-code]')];
        return folds.length===1&&folds.every(f=>!f.open)&&buttons.length>0&&buttons.every(b=>b.disabled);})()
        """
    /// A finished or stopped reply: its R code folded, Copy on, Open in R on, and Run on only for a whole reply.
    static func codeActions(run: Bool) -> String {
        """
        (()=>{const last=\(lastArticle);if(!last)return false;
        const fold=last.querySelector('details[data-r-block]');
        const copy=last.querySelector('button[data-code=copy]'),r=last.querySelector('button[data-code=r]');
        if(!fold||fold.open||!copy||copy.disabled||!r)return false;
        return r.textContent.startsWith('Run')?(\(run ? "true" : "false")||r.disabled):!r.disabled;})()
        """
    }
    /// No code on the page holds the stopped mark, and the mark has a paragraph to itself.
    static let markOutsideCode = """
        (()=>{const c=document.getElementById('messages');if(!c)return false;
        const mark='[Reply stopped before completion.]';
        const inCode=[...c.querySelectorAll('pre,code')].some(e=>e.textContent.includes(mark));
        const own=[...c.querySelectorAll('p')].filter(e=>e.textContent.trim()===mark).length;
        return !inCode&&own>0;})()
        """
    /// A kept reply that ended inside its R code. The block is closed before the mark, as the Learning page and Windows
    /// close it (the shared examples' "stopped" cases), so the mark is shown outside the code and this program's reader
    /// returns the cut block. A blank line comes before the mark in every place, as in Learning.
    static func closedBeforeMark(_ s: Surface, _ text: String, _ mark: String) async throws -> Bool {
        let line = "value_\(mark) <- 41"
        let ending: String = "\n\(fence)\n\n\(stoppedMark)"
        let fenced: Bool = text.hasSuffix(ending)
        let blocks = ConversationRScript.readBlocks(text)
        let code: String = blocks.last?.text ?? ""
        let readBack: Bool = blocks.count == 1 && code.contains(line) && !code.contains("Reply stopped")
        // An earlier interrupted reply may already have a stop marker. Wait for
        // this reply's marker after its opening words. The dock moves folded code
        // to the end of the message, even when the marker follows it in text.
        var page = ""
        try await wait("\(s.name): the stopped mark after \(line)") {
            page = await s.text()
            if leaked(page) { return true }
            guard let head = page.range(of:"HEAD_\(mark) ",options:.backwards) else { return false }
            return page[head.upperBound...].contains(stoppedMark)
        }
        let outside: Bool = await s.flag(markOutsideCode)
        return fenced && readBack && outside && !leaked(page)
    }
    /// The mark is the paragraph right after the paragraph or list where the reply stopped, and in no list item.
    static func markAfter(_ selector: String, _ words: String) -> String {
        """
        (()=>{const c=document.getElementById('messages');if(!c)return false;
        const mark='\(stoppedMark)';
        const at=[...c.querySelectorAll('\(selector)')].filter(e=>e.textContent.includes('\(words)'));
        if(at.length!==1||at[0].textContent.includes(mark))return false;
        const block=at[0].closest('ul,ol')||at[0],next=block.nextElementSibling;
        const inItem=[...c.querySelectorAll('li')].some(e=>e.textContent.includes(mark));
        return !!next&&next.tagName==='P'&&next.textContent.trim()===mark&&!inItem;})()
        """
    }
    /// The stream is held before this event, and these words are on the page.
    static func onPage(_ s: Surface, _ p: Service, _ events: Int, _ words: String, _ what: String) async throws {
        try await wait(what) {
            guard p.gate.reached == events else { return false }
            return (await s.text()).contains(words)
        }
    }
    static func asking(_ p: Service, _ what: String) -> String { "How do I learn statistics? \(p.name) \(what)" }

    /// The same checks for each place a reply is shown.
    static func replyChecks(_ s: Surface, _ p: Service, _ tag: String) async throws {
        let who = "\(p.name) in \(s.name)"
        func held(_ after: Int, _ words: String) async throws {
            try await onPage(s,p,after,words,"\(who): \(words) on the page")
        }
        func settled(_ what: String) async throws {
            try await wait("\(who): \(what)") { !s.busy() && p.idle() }
        }
        // Text before the reply is complete.
        var words = steps(tag + "a")
        var after = p.prepare(words,.whole,9)
        p.hold(after[1])
        try await s.ask(asking(p,"one"))
        try await held(after[1],"value_\(tag)a <- 41")
        var part = await s.text()
        let early = s.busy() && part.contains("HEAD_\(tag)a") && part.contains(unicode)
        try check(early && !part.contains("mean_\(tag)a") && !part.contains("TAIL_\(tag)a"),"\(who): the first words are on the page while the rest has not been sent")
        try check(!leaked(part),"\(who): no thinking, event or prompt text is on the page while the reply comes")
        try check(await s.replying(),"\(who): the reply shows as in progress, with Stop, as a ChatGPT reply does")
        if s.dock {
            try check(await s.flag(foldedAndOff),"\(who): the unfinished R code is folded under Suggested R code, and its buttons are off")
        }
        // A new question brings the view to the end, and the first words of its reply are followed there.
        let fromEnd: Double = await s.number("(()=>{const c=document.getElementById('messages');return c.scrollHeight-c.clientHeight-c.scrollTop})()")
        let distance: Int = Int(fromEnd.rounded())
        try check(fromEnd > -1 && fromEnd < 1.5,"\(who): a new question and the first words of its reply are followed to the end (\(distance) px from it)")
        // The page as it is at this moment, with the rest of the reply not yet sent.
        await s.keep("streaming-\(p.name)-\(s.name)")
        p.gate.open()
        try await settled("the whole reply")
        try await wait("\(who): the reply saved") { s.lastReply?["text"]?.contains("TAIL_\(tag)a") == true }
        var saved = s.lastReply
        try check(saved?["text"] == words.joined() && saved?["incomplete"] != "true","\(who): the saved reply is the stream's text, exactly")
        // Saving the last words and finishing the mock request both precede WebKit's
        // last render if an earlier update is still in flight. Check every page we
        // read for private text, even while waiting for the complete closing line.
        let closing = words[3]
        try await wait("\(who): the complete closing line on the page") {
            part = await s.text()
            return leaked(part) || part.contains(closing)
        }
        try check(part.contains(closing) && !leaked(part),"\(who): the whole reply is on the page, with nothing but its text")
        if s.dock {
            try await wait("\(who): the finished reply's code actions") { await s.flag(codeActions(run:true)) }
            try check(true,"\(who): when the reply is whole its R code stays folded and Copy and Open in R are on")
        }
        // Stop, part-way through the R block.
        for late in [false,true] {
            let mark = tag + (late ? "c" : "b")
            words = steps(mark)
            after = p.prepare(words,.whole,9)
            p.hold(after[1],late:late)
            SyntheticStream.afterStop = 0
            try await s.ask(asking(p,late ? "three" : "two"))
            try await held(after[1],"value_\(mark) <- 41")
            let began = Date()
            try await s.stop()
            if late { p.gate.open() }
            try await settled("Stop")
            let took = Date().timeIntervalSince(began)
            p.gate.open()
            try await wait("\(who): the stopped reply saved") { s.lastReply?["text"]?.hasSuffix(stoppedMark) == true }
            if s.dock && !late {
                // As on Windows: the status line says that the reply stopped, and the question waits in its box.
                try await wait("\(who): the status line after Stop") { (await s.notice()).hasPrefix("Reply stopped.") }
                try check(true,"\(who): after Stop the status line says that the reply stopped")
            }
            saved = s.lastReply
            let text = saved?["text"] ?? ""
            let kept = text.hasPrefix("HEAD_\(mark)") && text.contains("value_\(mark) <- 41") && !text.contains("mean_\(mark)") && !text.contains("TAIL_\(mark)")
            part = await s.text()
            let clean = !part.contains("mean_\(mark)") && !part.contains("TAIL_\(mark)") && !leaked(part)
            if late {
                try check(kept && clean && SyntheticStream.afterStop > 3,"\(who): \(SyntheticStream.afterStop) events handed over after Stop are not shown and not saved")
            } else {
                let milliseconds: Int = Int(took * 1000)
                try check(kept && clean && took < 3,"\(who): Stop ends the reply at once (\(milliseconds) ms) and keeps what was shown, marked as stopped")
            }
            if s.dock { try check(saved?["incomplete"] == "true","\(who): the stopped reply is saved as incomplete\(late ? ", whatever came after Stop" : "")") }
            let closedStop: Bool = try await closedBeforeMark(s,text,mark)
            try check(closedStop,"\(who): a reply stopped inside its R code has the block closed before the mark, which is shown outside the code")
            if s.dock {
                // The block that was closed now counts as code of the reply. The reply is incomplete, so it is not run.
                try await wait("\(who): the buttons of the code that was cut off") { await s.flag(codeActions(run:false)) }
                let notRun: Bool = saved?["incomplete"] == "true"
                try check(notRun,"\(who): the code that was cut off by Stop is folded with Copy, and cannot be run")
            }
        }
        p.late(false)
        // Stop after the R block is whole: its code can be copied or opened for review, not run.
        if s.dock {
            words = steps(tag + "d")
            after = p.prepare(words,.whole,9)
            p.hold(after[2])
            try await s.ask(asking(p,"four"))
            try await held(after[2],"mean_\(tag)d")
            try await s.stop()
            try await settled("Stop after the code")
            p.gate.open()
            try await wait("\(who): the stopped reply saved") { s.lastReply?["text"]?.hasSuffix(stoppedMark) == true }
            try await wait("\(who): the stopped reply's code actions") { await s.flag(codeActions(run:false)) }
            try check(s.lastReply?["incomplete"] == "true","\(who): a reply stopped after its R code keeps Copy and Open in R, and cannot be run")
        }
        // A failure after text, and a stream that ends early.
        for (ending, what) in [(Ending.failed(1),"fails"),(.cut(1),"ends early")] {
            let mark = tag + (what == "fails" ? "e" : "f")
            words = steps(mark)
            after = p.prepare(words,ending,9)
            p.hold(.max)
            try await s.ask(asking(p,what))
            try await settled("a reply that \(what)")
            try await wait("\(who): the partial reply saved") { s.lastReply?["text"]?.hasSuffix(stoppedMark) == true }
            let text = s.lastReply?["text"] ?? ""
            let kept = text.contains("value_\(mark) <- 41") && !text.contains("mean_\(mark)") && !text.contains("TAIL_\(mark)")
            let said = await s.notice()
            let named = said.contains(what == "fails" ? p.failureWords : "was lost before the reply was complete")
            try check(kept && named && !leaked(said),"\(who): a reply that \(what) part-way keeps its text as incomplete and says: \(said)")
            if s.dock { try check(s.lastReply?["incomplete"] == "true","\(who): the reply that \(what) is saved as incomplete, so it cannot be run") }
            let closedEnd: Bool = try await closedBeforeMark(s,text,mark)
            try check(closedEnd,"\(who): a reply that \(what) inside its R code has the block closed before the mark, which is shown outside the code")
            if s.dock {
                try await wait("\(who): the buttons of the code that was cut off") { await s.flag(codeActions(run:false)) }
                let notRun: Bool = s.lastReply?["incomplete"] == "true"
                try check(notRun,"\(who): the code that was cut off when the reply \(what) is folded with Copy, and cannot be run")
            }
        }
        // Stop part-way through a paragraph, and part-way through a list item: the mark follows a blank line, so it is a
        // paragraph of its own after that paragraph or list, as in Learning and on Windows.
        let cuts: [(String, String, String, String, String)] = [
            ("p","a paragraph","PARA_\(tag)g first words with \(unicode)"," and the rest of the sentence.\n\n","PARA_\(tag)g"),
            ("li","a list","LIST_\(tag)h steps:\n\n- ITEM1_\(tag)h first step\n- ITEM2_\(tag)h second st","ep\n- ITEM3_\(tag)h third step\n\n","ITEM2_\(tag)h")]
        for (selector, place, opening, rest, shown) in cuts {
            words = [opening,rest,"TAIL_\(shown) closing words."]
            after = p.prepare(words,.whole,9)
            p.hold(after[0])
            try await s.ask(asking(p,"stopped in \(place)"))
            try await held(after[0],shown)
            try await s.stop()
            try await settled("Stop in \(place)")
            p.gate.open()
            try await wait("\(who): the reply stopped in \(place) saved") { s.lastReply?["text"]?.hasSuffix(stoppedMark) == true }
            let wanted: String = opening + "\n\n" + stoppedMark
            let kept: Bool = s.lastReply?["text"] == wanted
            try check(kept,"\(who): a reply stopped part-way through \(place) is kept with a blank line before the mark")
            try await wait("\(who): the mark after \(place)") { await s.flag(markAfter(selector,shown)) }
            try check(true,"\(who): a reply stopped part-way through \(place) shows the mark as a paragraph of its own after it")
        }
    }

    /// Scrolling in the dock, by Windows' rule (Learning/conversation.mjs): the view follows from the end, within 4 pixels of
    /// it, or from where it was last left following; any other place, and selected text, are kept.
    static func scrollChecks(_ s: Surface, _ p: Service, _ tag: String) async throws {
        let who = "\(p.name) in \(s.name)"
        func name(_ step: Int) -> String { String(format:"P%02d_",step) + tag }
        let words = (0..<31).map { name($0) + " words with \(unicode) to make a reply that is long enough to scroll in a short pane.\n\n" }
        let after = p.prepare(words,.whole,40)
        var step = 12
        func shown() async throws {
            let events = after[step], marker = name(step)
            try await onPage(s,p,events,marker,"\(who): step \(step) on the page")
        }
        func next() async throws {
            step += 1
            p.gate.limit = after[step]
            try await shown()
        }
        let chat = "const c=document.getElementById('messages');"
        /// How far the view is from the end, and where it is.
        func gap() async -> Double { await s.number("(()=>{\(chat)return c.scrollHeight-c.clientHeight-c.scrollTop})()") }
        func top() async -> Double { await s.number("document.getElementById('messages').scrollTop") }
        func atEnd() async -> Bool { await s.flag("(()=>{\(chat)return c.scrollTop+c.clientHeight>=c.scrollHeight-4})()") }
        /// Puts the view this many pixels before the end and lets the page hear of it.
        func back(_ pixels: Int) async throws {
            _ = await s.page("(()=>{\(chat)c.scrollTop=c.scrollHeight-c.clientHeight-\(pixels);return true})()")
            try await Task.sleep(nanoseconds:60_000_000)
        }
        p.hold(after[step])
        try await s.ask(asking(p,"scroll"))
        try await shown()
        let length = await s.number("(()=>{\(chat)return c.scrollHeight-c.clientHeight})()")
        try check(length > 200,"\(who): the conversation is long enough to scroll (\(Int(length)) px)")
        try check(await gap() < 1.5,"\(who): a new question and its reply are followed to the end")
        try await next()
        try check(await gap() < 1.5,"\(who): a reader at the end follows the growing reply")
        try await back(4)
        try await next()
        try check(await gap() < 1.5,"\(who): 4 px from the end still follows")
        try await back(5)
        var place = await top()
        try await next()
        var moved = abs(await top() - place)
        var away = !(await atEnd())
        try check(moved < 1 && away,"\(who): 5 px from the end keeps its place")
        try await back(0)
        try await next()
        try check(await gap() < 1.5,"\(who): back at the end, following resumes")
        try await back(40)
        place = await top()
        try await next()
        moved = abs(await top() - place)
        away = !(await atEnd())
        try check(moved < 1 && away,"\(who): a short scroll back of 40 px, inside the 80 px that used to follow, keeps its place")
        try await back(0)
        try await next()
        // The view gets shorter under a reader who did not scroll: on the Mac the status line under the conversation grows.
        let hidden = await s.number("(()=>{\(chat)const top=c.scrollTop;c.style.height=(c.clientHeight-60)+'px';c.scrollTop=top;return c.scrollHeight-c.clientHeight-c.scrollTop})()")
        try await Task.sleep(nanoseconds:60_000_000)
        try await next()
        let followed = await gap()
        try check(hidden > 50 && followed < 1.5,"\(who): a view made 60 px shorter keeps following when the reader stayed put")
        _ = await s.page("(()=>{\(chat)c.style.removeProperty('height');return true})()")
        try await Task.sleep(nanoseconds:60_000_000)
        try await next()
        try check(await gap() < 1.5,"\(who): and keeps following when the view is as tall as before")
        _ = await s.page("(()=>{\(chat)const top=c.scrollTop;c.style.height=(c.clientHeight-60)+'px';c.scrollTop=top-5;return true})()")
        try await Task.sleep(nanoseconds:60_000_000)
        place = await top()
        try await next()
        moved = abs(await top() - place)
        away = !(await atEnd())
        try check(moved < 1 && away,"\(who): a reader who scrolled back 5 px after the view got shorter keeps the place")
        _ = await s.page("(()=>{\(chat)c.style.removeProperty('height');return true})()")
        try await back(0)
        try await next()
        // The conversation gets narrower under a reader who did not scroll, so its lines wrap again: a dock made narrower,
        // or a scroll bar that appears. (Windows found its WebView2 moving the view there by scroll anchoring.)
        // The page's body is narrowed, not the conversation's own style: a style change on the scrolling element itself
        // would switch scroll anchoring off for that layout, and hide what a real change of width does.
        let anchoring = await s.flag("CSS.supports('overflow-anchor','auto')")
        place = await top()
        let taller = await s.number("(()=>{\(chat)const before=c.scrollHeight;document.body.style.width=Math.round(document.body.clientWidth*0.6)+'px';return c.scrollHeight-before})()")
        try await Task.sleep(nanoseconds:120_000_000)
        let byItself = await top() - place
        try await next()
        let wrapped = await gap()
        let grew: Int = Int(taller), has: String = anchoring ? "has" : "has no", drift: String = String(format:"%.1f",byItself)
        let note = "\(grew) px taller; this WebKit \(has) scroll anchoring, and the view moved \(drift) px by itself"
        try check(taller > 20 && wrapped < 1.5,"\(who): a conversation made narrower, so that its lines wrap again, keeps following when the reader stayed put (\(note))")
        _ = await s.page("(()=>{document.body.style.removeProperty('width');return true})()")
        try await Task.sleep(nanoseconds:120_000_000)
        try await next()
        try check(await gap() < 1.5,"\(who): and keeps following when it is as wide as before")
        // A reader who scrolled back keeps the place through the same change of width.
        try await back(200)
        place = await top()
        _ = await s.page("(()=>{document.body.style.width=Math.round(document.body.clientWidth*0.6)+'px';return true})()")
        try await Task.sleep(nanoseconds:120_000_000)
        try await next()
        away = !(await atEnd())
        try check(away,"\(who): a reader who scrolled back is not taken to the end when the conversation gets narrower")
        _ = await s.page("(()=>{document.body.style.removeProperty('width');return true})()")
        try await Task.sleep(nanoseconds:120_000_000)
        try await back(0)
        try await next()
        try check(await gap() < 1.5,"\(who): and back at the end, following resumes")
        // Selected text holds the view, even at the end.
        let select = """
            (()=>{const w=document.createTreeWalker(document.getElementById('messages'),NodeFilter.SHOW_TEXT);let n;
            while(n=w.nextNode()){const i=n.textContent.indexOf('\(name(3))');if(i>=0){const r=document.createRange();r.setStart(n,i);r.setEnd(n,i+\(name(3).count));
            const s=getSelection();s.removeAllRanges();s.addRange(r);return s.toString();}}return '';})()
            """
        let selected = await s.page(select) as? String
        try await back(0)
        place = await top()
        try await next()
        moved = abs(await top() - place)
        let still = await s.page("getSelection().toString()") as? String
        try check(selected == name(3) && still == selected && moved < 1,"\(who): selected text stays selected and holds the view, even at the end")
        _ = await s.page("(()=>{getSelection().removeAllRanges();return true})()")
        try await back(0)
        try await next()
        try check(await gap() < 1.5,"\(who): with the selection cleared and the view at the end, following resumes")
        _ = await s.page("(()=>{\(chat)c.scrollTop=0;return true})()")
        try await Task.sleep(nanoseconds:60_000_000)
        p.gate.open()
        try await wait("\(who): the long reply") { !s.busy() && p.idle() }
        try check(await top() < 1,"\(who): a reader at the top stays there while the reply finishes")
        // A new question is followed from wherever the reader was.
        let again = p.prepare(steps(tag + "n"),.whole,9)
        p.hold(again[0])
        try await s.ask(asking(p,"after scrolling up"))
        try await onPage(s,p,again[0],"HEAD_\(tag)n","\(who): the new reply on the page")
        try check(await gap() < 1.5,"\(who): a new question brings the view to the end from the top")
        p.gate.open()
        try await wait("\(who): the new reply") { !s.busy() && p.idle() }
    }

    /// Learning's page is the shared one on both platforms: it follows a growing reply from within 80 pixels, and brings a
    /// question that is sent to the end from anywhere.
    static func learningScrollChecks(_ s: Surface, _ p: Service, _ tag: String) async throws {
        let who = "\(p.name) in \(s.name)"
        func name(_ step: Int) -> String { String(format:"L%02d_",step) + tag }
        let words = (0..<16).map { name($0) + " words with \(unicode) to make a reply that is long enough to scroll in Learning.\n\n" }
        let after = p.prepare(words,.whole,40)
        var step = 9
        func next() async throws {
            step += 1
            p.gate.limit = after[step]
            let events = after[step], marker = name(step)
            try await onPage(s,p,events,marker,"\(who): step \(step) on the page")
        }
        let chat = "const c=document.getElementById('messages');"
        func gap() async -> Double { await s.number("(()=>{\(chat)return c.scrollHeight-c.clientHeight-c.scrollTop})()") }
        func back(_ pixels: Int) async -> Double {
            await s.number("(()=>{\(chat)c.scrollTop=c.scrollHeight-c.clientHeight-\(pixels);return c.scrollTop})()")
        }
        p.hold(after[step])
        try await s.ask(asking(p,"scroll"))
        try await onPage(s,p,after[9],name(9),"\(who): the long reply on the page")
        let length = await s.number("(()=>{\(chat)return c.scrollHeight-c.clientHeight})()")
        try check(length > 200,"\(who): the conversation is long enough to scroll (\(Int(length)) px)")
        _ = await back(40)
        try await next()
        try check(await gap() < 1.5,"\(who): 40 px from the end follows, by the shared page's 80 px rule")
        let place = await back(120)
        try await next()
        let moved = abs(await s.number("document.getElementById('messages').scrollTop") - place)
        try check(moved < 1,"\(who): 120 px from the end keeps its place")
        _ = await back(0)
        p.gate.open()
        try await wait("\(who): the long reply") { !s.busy() && p.idle() }
        // A question sent from the top of the conversation brings the view to its end, as in the dock: the shared page does
        // this from learning-v2.1.1. Before it, only a question asked within 80 px of the end was followed.
        let again = p.prepare(steps(tag + "n"),.whole,9)
        p.hold(again[0])
        let above: Double = await s.number("(()=>{\(chat)c.scrollTop=0;return c.scrollHeight-c.clientHeight})()")
        try await s.ask(asking(p,"after scrolling up"))
        try await onPage(s,p,again[0],"HEAD_\(tag)n","\(who): the new reply on the page")
        let ended: Double = await gap()
        let started: Int = Int(above.rounded()), stood: Int = Int(ended.rounded())
        try check(above > 200 && ended < 1.5,"\(who): a question sent from the top, \(started) px above the end, brings the view to the end (\(stood) px from it)")
        p.gate.open()
        try await wait("\(who): the new reply") { !s.busy() && p.idle() }
    }

    static func label(_ view: NSView, _ id: String) -> String {
        if let field = view as? NSTextField, field.identifier?.rawValue == id { return field.isHidden ? "" : field.stringValue }
        for child in view.subviews {
            let found = label(child,id)
            if !found.isEmpty { return found }
        }
        return ""
    }

    static func appChecks(_ v: Viewer) async throws {
        let store = ClaudeTestStore(), transport = Claude()
        let microsoft = FixtureCredentials(), workIQ = WorkIQ()
        var forced = [String:Any]()
        v.aiService.shutdown()
        v.aiService = AIService(v,credentials:microsoft,http:workIQ,claudeCredentials:store,claudeHTTP:transport,policy:{
            AIProviderPolicy(managed:forced,preferred:AIProviderPreference.defaultProvider)
        })
        transport.cut = SyntheticStream.byEvent
        workIQ.cut = SyntheticStream.byEvent
        v.window.setContentSize(NSSize(width:1200,height:850))

        // The two providers.
        let claude = Service("Claude"), copilot = Service("Microsoft Copilot")
        claude.failureWords = "Claude is busy"
        copilot.failureWords = "The connection to Microsoft Copilot was lost"
        transport.beforePiece = { await claude.gate.pass($0) }
        claude.prepare = { steps, ending, size in
            var events = [Claude.start] + Claude.thinking
            events.append(Claude.event("content_block_start",["index":1,"content_block":["type":"text","text":""]]))
            var after = [Int]()
            for step in steps {
                events += SyntheticStream.parts(step,of:size).map { Claude.delta($0) }
                after.append(events.count)
            }
            let close = [Claude.event("content_block_stop",["index":1])]
            switch ending {
            case .whole: events += close + Claude.end("end_turn")
            case .cut(let step): events = Array(events.prefix(after[step]))
            case .failed(let step):
                events = Array(events.prefix(after[step])) + [Claude.event("error",["error":["type":"overloaded_error","message":"PRIVATE_CLAUDE_DETAIL"]])]
            case .limit(let step): events = Array(events.prefix(after[step])) + close + Claude.end("max_tokens")
            case .refused(let step): events = Array(events.prefix(after[step])) + close + Claude.end("refusal")
            }
            transport.events = events
            return after
        }
        claude.late = { transport.late = $0 }
        claude.idle = { transport.active == 0 }
        claude.connect = {
            forced = ["AIProvider":"Claude"]
            v.aiService.synchronise()
            try await v.aiService.claude?.verify(Claude.a)
            try await wait("Claude connected") { v.aiService.recipient != nil && !v.aiService.isCheckingAccount }
            v.aiSharing.approve()
        }
        claude.replaceAccount = { store.value = ClaudeCredential(key:Claude.b,model:"claude-sonnet-new") }
        copilot.prepare = { steps, ending, size in
            var texts = [String](), so = "", after = [Int]()
            for step in steps {
                for part in SyntheticStream.parts(step,of:size) { so += part; texts.append(so) }
                after.append(texts.count)
            }
            let whole = so
            var count = texts.count, complete = true, lost = false
            switch ending {
            case .whole: break
            case .cut(let step), .limit(let step), .refused(let step): count = after[step]; complete = false
            case .failed(let step): count = after[step]; complete = false; lost = true
            }
            let updates = Array(texts.prefix(count))
            workIQ.events = { id, prompt in
                var out = updates.map { WorkIQ.update(id,$0) }
                if complete { out.append(WorkIQ.last(id,prompt:prompt,whole)) }
                return out
            }
            workIQ.beforePiece = { index in
                await copilot.gate.pass(index)
                if lost && index == count { throw CopilotFailure.interrupted }
            }
            return after
        }
        copilot.late = { workIQ.late = $0 }
        copilot.idle = { workIQ.active == 0 }
        copilot.connect = {
            forced = ["AIProvider":"MicrosoftCopilot","CopilotTenantId":workIQ.config.tenant,"CopilotClientId":workIQ.config.client]
            microsoft.items[workIQ.config.key] = CopilotGrant(user:workIQ.user,refresh:"first")
            v.aiService.synchronise()
            try await v.aiService.refreshAccount()
            try await wait("Copilot connected") { v.aiService.recipient != nil && !v.aiService.isCheckingAccount }
            v.aiSharing.approve()
        }
        copilot.replaceAccount = { microsoft.items[workIQ.config.key] = CopilotGrant(user:"00000000-0000-4000-9000-000000000002",refresh:"other") }

        // The four places a reply is shown.
        guard let worksheet = v.active, worksheet.kind == "grid" else { throw CopilotFailure.changed }
        try await claude.connect()
        v.openWorksheetAI(worksheet)
        guard let pane = v.worksheetAI else { throw CopilotFailure.changed }
        try await wait("the worksheet pane") { pane.visible && !worksheet.web.isLoading && worksheet.aiWorksheet != nil && !v.aiService.isCheckingAccount }
        func grid(_ script: String) async throws {
            _ = try await worksheet.web.callAsyncJavaScript(script + ";return true",arguments:[:],in:nil,contentWorld:.page)
        }
        try await grid("const g=statsDirectGrid;['QZAGE','26','53','68'].forEach((text,row)=>g.setCellText({col:0,row,text}));g.selectCells({x:0,y:1,width:1,height:3})")
        try await wait("the selected range") { worksheet.aiWorksheet?.label.contains("A2:A4") == true }
        let assist = Surface("Worksheet AI Assist",dock:true)
        assist.ask = { question in
            if v.active !== worksheet { v.tabs.selectTabViewItem(worksheet.item) }
            if !pane.visible { v.openWorksheetAI(worksheet) }
            pane.input.string = question
            pane.send()
        }
        assist.busy = { pane.isBusy }
        assist.stop = { pane.stop() }
        assist.page = { try? await pane.transcript.web.evaluateJavaScript($0) }
        assist.web = { pane.transcript.web }
        assist.rows = { pane.conversationMessages }
        assist.notice = { label(pane.view,"worksheet-ai-notice") }
        assist.replying = {
            let activity = pane.replyActivity
            return !activity.isHidden && activity.label.stringValue == "Reply in progress…" && !pane.stopButton.isHidden && pane.stopButton.isEnabled
        }
        let ai = v.scriptAI
        func docked(_ name: String, _ doc: Document) -> Surface {
            let surface = Surface(name,dock:true)
            surface.ask = { question in
                if v.active !== doc { v.tabs.selectTabViewItem(doc.item) }
                if ai.scriptID != doc.id || !ai.visible { ai.open(doc) }
                ai.input.string = question
                ai.send()
            }
            surface.busy = { ai.isBusy }
            surface.stop = { ai.stop() }
            surface.page = { try? await ai.transcript.web.evaluateJavaScript($0) }
            surface.web = { ai.transcript.web }
            surface.rows = { ai.scriptID == doc.id ? ai.conversation?.messages ?? [] : ai.conversations[doc.id]?.messages ?? [] }
            surface.notice = { ai.notice.stringValue }
            surface.replying = {
                let activity = ai.replyActivity
                return !activity.isHidden && activity.label.stringValue == "Reply in progress…" && ai.stopButton.isEnabled
            }
            return surface
        }
        let script = v.makeRScript(script:"print('SYNTHETIC_SCRIPT_41')",saved:true)
        let code = docked("Script AI",script)
        let report = v.makeReport()
        v.appendReport(ReportEntry(id:UUID().uuidString,title:"Paired Student t test",operation:"TPaired",
                                   body:"<p>Mean of differences = 56.111111 (n = 9)</p><p>QZVISIBLE_RESULT</p>",record:nil),to:report)
        let results = docked("Report AI",report)
        v.openLearning()
        guard let learning = v.documents.first(where:{ $0.kind == "learn" }) else { throw CopilotFailure.changed }
        try await wait("Learning") { learning.learningRendererReady }
        learning.learningSourceID = "__none__"
        let lesson = Surface("Learning",dock:false)
        func inLesson(_ script: String) async -> Any? { try? await learning.web.evaluateJavaScript(script) }
        lesson.ask = { question in
            if v.active !== learning { v.tabs.selectTabViewItem(learning.item) }
            _ = try await v.learningJavaScript(learning,"({ok:(document.getElementById('question').value=\(v.jsString(question)),document.getElementById('send').click(),true)})")
        }
        lesson.busy = { learning.learningTask != nil }
        lesson.stop = { _ = try await v.learningJavaScript(learning,"({ok:(document.getElementById('stop').click(),true)})") }
        lesson.page = { await inLesson($0) }
        lesson.web = { learning.web }
        lesson.rows = {
            let rows = learning.learningState?["conversation"] as? [[String:Any]] ?? []
            return rows.map { ["role":$0["role"] as? String ?? "","text":$0["text"] as? String ?? ""] }
        }
        lesson.notice = { await inLesson("document.getElementById('notice').textContent") as? String ?? "" }
        lesson.replying = {
            await inLesson("!!document.getElementById('stop')&&document.querySelector('#streamedReply .message-label')?.textContent==='TUTOR · REPLYING'") as? Bool == true
        }

        for (p, tag) in [(claude,"c"),(copilot,"m")] {
            try await p.connect()
            try await wait("\(p.name) named in Learning") { (await inLesson("document.getElementById('sendHelp')?.textContent") as? String)?.contains(p.name) == true }
            for (s, mark) in [(assist,"w"),(code,"s"),(results,"r"),(lesson,"l")] {
                try await replyChecks(s,p,tag + mark)
            }
            try await scrollChecks(assist,p,tag + "w")
            try await scrollChecks(code,p,tag + "s")
            try await scrollChecks(results,p,tag + "r")
            try await learningScrollChecks(lesson,p,tag + "l")
            // Learning: Open in R on a reply still coming opens nothing.
            var after = p.prepare(steps(tag + "lo"),.whole,9)
            p.hold(after[2])
            let scripts = v.documents.filter { $0.kind == "r" }.count
            try await lesson.ask(asking(p,"open in R"))
            try await onPage(lesson,p,after[2],"mean_\(tag)lo","\(p.name) in Learning: the R block on the page")
            _ = await inLesson("(()=>{document.getElementById('notice').textContent='';return true})()")
            // From learning-v2.1.1 the page turns Copy and Open in R off in a reply that is still coming.
            let off = await lesson.flag("(()=>{const b=[...document.querySelectorAll('#streamedReply .code-actions button[data-code]')];return b.length>1&&b.every(x=>x.disabled)})()")
            try check(off,"\(p.name) in Learning: Copy and Open in R are off in a reply still coming")
            // Asked all the same, as an earlier page asked: the app refuses.
            let clicked = await lesson.flag("(()=>{const b=document.querySelector('#streamedReply button[data-code=r]');if(!b)return false;b.disabled=false;b.click();return true})()")
            try await wait("\(p.name) in Learning: the refusal") { !(await lesson.notice()).isEmpty }
            let refusal = await lesson.notice()
            let opened = v.documents.filter { $0.kind == "r" }.count - scripts
            try check(clicked && opened == 0 && refusal == Viewer.replyStillArriving,"\(p.name) in Learning: Open in R on a reply still coming opens nothing, and says: \(refusal)")
            p.gate.open()
            try await wait("\(p.name) in Learning: the reply") { !lesson.busy() && p.idle() }
            // Stop, then another document in the same pane: what is handed over later reaches neither conversation.
            after = p.prepare(steps(tag + "x"),.whole,9)
            p.hold(after[1],late:true)
            SyntheticStream.afterStop = 0
            try await code.ask(asking(p,"then another document"))
            try await onPage(code,p,after[1],"value_\(tag)x <- 41","\(p.name) in Script AI: the held reply")
            v.tabs.selectTabViewItem(report.item)
            ai.open(report)
            p.gate.open()
            try await wait("\(p.name): the late events") { p.idle() }
            try await Task.sleep(nanoseconds:200_000_000)
            let other = await results.text()
            let behind = code.rows()
            let kept = behind.contains { $0["role"] == "assistant" && $0["text"]?.contains("\(tag)x") == true }
            let asked = behind.last?["role"] == "user"
            let apart = !other.contains("HEAD_\(tag)x") && !kept && asked
            try check(apart && SyntheticStream.afterStop > 3,
                      "\(p.name): a reply stopped by opening another document is kept in neither conversation, as on Windows, and \(SyntheticStream.afterStop) late events change nothing")
            p.late(false)
            // A workbook that changes while its reply comes.
            if v.active !== worksheet { v.tabs.selectTabViewItem(worksheet.item) }
            if !pane.visible { v.openWorksheetAI(worksheet) }
            try await grid("statsDirectGrid.selectCells({x:0,y:1,width:1,height:3})")
            try await wait("the selected range") { worksheet.aiWorksheet?.label.contains("A2:A4") == true }
            if pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
            if pane.share.state == .off { pane.share.performClick(nil) }
            if pane.confirm.state == .off { pane.confirm.performClick(nil) }
            after = p.prepare(steps(tag + "g"),.whole,9)
            p.hold(after[1],late:true)
            try await assist.ask("Calculate this mean, \(p.name)")
            try await onPage(assist,p,after[1],"value_\(tag)g <- 41","\(p.name) in Worksheet AI Assist: the held reply")
            let version = worksheet.gridVersion
            try await grid("statsDirectGrid.setCellText({col:0,row:1,text:'\(p === claude ? 27 : 28)'})")
            try await wait("the workbook's change") { worksheet.gridVersion != version }
            p.gate.open()
            try await wait("\(p.name) in Worksheet AI Assist: the reply stopped by the change") { !assist.busy() && p.idle() }
            var said = await assist.notice()
            var page = await assist.text()
            try check(!page.contains("TAIL_\(tag)g") && !page.contains("mean_\(tag)g") && !said.isEmpty,
                      "\(p.name) in Worksheet AI Assist: a workbook edited while its reply comes stops the reply there, and says: \(said)")
            p.late(false)
            if pane.share.state == .on { pane.share.performClick(nil) }
            if p === claude {
                // A reply cut at Claude's limit keeps what came, as incomplete. One that Claude declined is withdrawn.
                _ = p.prepare(steps(tag + "y"),.limit(2),9)
                p.hold(.max)
                try await code.ask(asking(p,"at the limit"))
                try await wait("Claude in Script AI: the reply cut at the limit") { !code.busy() && p.idle() && code.lastReply?["text"]?.contains("mean_\(tag)y") == true }
                let cut = code.lastReply
                said = await code.notice()
                let keptAll = cut?["text"]?.hasSuffix(stoppedMark) == true && cut?["incomplete"] == "true"
                try check(keptAll && said.contains("Claude reached its response limit"),"Claude in Script AI: a reply cut at the limit keeps what came as incomplete, and says: \(said)")
                after = p.prepare(steps(tag + "z"),.refused(1),9)
                p.hold(after[1])
                try await code.ask(asking(p,"declined"))
                try await onPage(code,p,after[1],"value_\(tag)z <- 41","Claude in Script AI: the held reply")
                p.gate.open()
                try await wait("Claude in Script AI: the declined reply") { !code.busy() && p.idle() }
                try await wait("Claude in Script AI: the withdrawn text") { !(await code.text()).contains("HEAD_\(tag)z") }
                said = await code.notice()
                let none = !code.rows().contains { $0["text"]?.contains("HEAD_\(tag)z") == true }
                try check(none && said.contains("Claude declined this request"),"Claude in Script AI: text shown before Claude declined is withdrawn and not saved, and says: \(said)")
            }
            // Another account in this one's place while a reply comes. Nothing follows for this provider.
            after = p.prepare(steps(tag + "k"),.whole,9)
            p.hold(after[1],late:true)
            try await code.ask(asking(p,"then another account"))
            try await onPage(code,p,after[1],"value_\(tag)k <- 41","\(p.name) in Script AI: the held reply")
            p.replaceAccount()
            p.gate.open()
            try await wait("\(p.name) in Script AI: the reply stopped by the change") { !code.busy() && p.idle() }
            said = await code.notice()
            page = await code.text()
            try check(!page.contains("TAIL_\(tag)k") && !page.contains("mean_\(tag)k") && !said.isEmpty && said != "Reply stopped.",
                      "\(p.name) in Script AI: another account saved while a reply comes stops the reply there, and says: \(said)")
            p.late(false)
        }
    }

    // MARK: The streams shared with Windows

    /// The streams that StatsDirect for Windows and for the Mac both read: Tests/Fixtures/Streams/streams.json, the file of
    /// the Windows repository unchanged. Every case goes through the real connection code with its bytes arriving in
    /// pieces of nine sizes and must end as the file says. The requirements are those of Windows' own runner
    /// (StreamingChecks.cs, TestStreamFixtures): the sentence, the complete text, nothing shown twice, nothing shown from
    /// outside the answer, and text shown before the end.
    static func sharedStreamChecks() async throws {
        guard let path = ProcessInfo.processInfo.environment["STATSDIRECT_TEST_STREAMS"] else {
            throw ChatGPTTutor.Failure(message:"The shared streams were not given: STATSDIRECT_TEST_STREAMS is not set")
        }
        let file = try Data(contentsOf:URL(fileURLWithPath:path))
        guard let document = try JSONSerialization.jsonObject(with:file) as? [String:Any], let prompt = document["prompt"] as? String,
              let conversation = document["conversation"] as? String, let cases = document["cases"] as? [[String:Any]] else {
            throw ChatGPTTutor.Failure(message:"The shared streams cannot be read")
        }
        let digest = SHA256.hash(data:file).map { String(format:"%02x",$0) }.joined()
        let providers = cases.compactMap { $0["provider"] as? String }
        let both = providers.filter { $0 == "claude" }.count >= 12 && providers.filter { $0 == "copilot" }.count >= 12
        try check(both && providers.count == cases.count,"shared streams: \(cases.count) cases for both services (file SHA-256 \(digest))")

        let service = Claude()
        let claude = ClaudeClient(store:ClaudeTestStore(),http:service,secret:Data(repeating:11,count:32),permitted:{ true })
        try await claude.verify(Claude.b)
        guard let claudeRecipient = claude.recipient else { throw ClaudeFailure.changed }
        let config = CopilotRegistration.organisation
        let store = FixtureCredentials(), mock = WorkIQ()
        let copilot = CopilotClient(registration:config,secret:Data(repeating:7,count:32),credentials:store,http:mock,permitted:{ true })
        store.items[config.key] = CopilotGrant(user:mock.user,refresh:"first")
        try await copilot.refreshAccount()
        guard let copilotRecipient = copilot.recipient else { throw CopilotFailure.invalidAccount }
        mock.conversation = conversation
        // What Windows sends in its own run of these streams: the prompt as the whole message.
        let body = try JSONSerialization.data(withJSONObject:["message":["text":prompt]])
        let context = ApprovedAIContext(delivered:{})
        // Windows' sentences, word for word: the Mac must say the same of the same stream.
        let sentences: [String:[String:String]] = [
            "claude":["interrupted":"The connection to Claude was lost before the reply was complete. Try again.",
                      "limit":"Claude reached its response limit. Ask for a shorter answer or share less material.",
                      "declined":"Claude declined this request.","busy":"Claude is busy. Try again later.",
                      "unusable":"Claude did not return a usable response."],
            "copilot":["interrupted":"The connection to Microsoft Copilot was lost before the reply was complete. Try again.",
                       "unusable":"Microsoft Copilot did not return a usable reply."]]
        func same(_ a: String, _ b: String) -> Bool { a.utf8.elementsEqual(b.utf8) }
        for item in cases {
            guard let name = item["name"] as? String, let provider = item["provider"] as? String, let result = item["result"] as? String,
                  let stream = item["stream"] as? String else { throw ChatGPTTutor.Failure(message:"A shared stream cannot be read") }
            let text = item["text"] as? String ?? "", received = item["received"] as? String ?? ""
            let never = (item["never"] as? [String] ?? []) + ["SYNTHETIC_QUESTION","\"type\"","turnCount"]
            let states = item["states"] as? [String], withdrawn = item["withdrawn"] as? Bool == true
            let expected = result == "complete" ? nil : sentences[provider]?[result]
            guard result == "complete" || expected != nil else { throw ChatGPTTutor.Failure(message:"Unknown result in the shared streams: \(result)") }
            var early = false
            for size in [1,2,3,5,7,13,64,1000,Int.max] {
                let cut: (Data) -> [Data] = size == Int.max ? SyntheticStream.whole : { SyntheticStream.pieces($0,sizes:[size]) }
                var shown = [String](), answer: String?, failure: String?
                do {
                    if provider == "claude" {
                        service.events = [stream]
                        service.cut = cut
                        answer = try await claude.ask(expected:claudeRecipient,context:context,prompt:("Synthetic instructions.",prompt)) { shown.append($0) }.text
                    } else {
                        mock.events = { _, _ in [stream] }
                        mock.cut = cut
                        answer = try await copilot.ask(expected:copilotRecipient,question:"SYNTHETIC_QUESTION Compare before and after.",body:body,
                                                       context:context) { shown.append($0) }
                    }
                } catch { failure = error.localizedDescription }
                let pace: String = size == Int.max ? "all at once" : "\(size) bytes at a time"
                let at = "\(name), \(pace): "
                func refuse(_ what: String) -> ChatGPTTutor.Failure { ChatGPTTutor.Failure(message:"shared streams: " + at + what) }
                let ended: String = failure ?? "a complete reply"
                guard failure == expected else { throw refuse("ended as \"\(ended)\".") }
                if expected == nil {
                    guard let answer, same(answer,text) else { throw refuse("the complete reply is not the text of the stream.") }
                }
                let outside = shown.contains { state in never.contains { state.contains($0) } }
                if outside { throw refuse("words that are not answer text were shown.") }
                let repeated = zip(shown,shown.dropFirst()).contains { same($0,$1) }
                if repeated { throw refuse("the same text was given twice.") }
                var visible = shown
                if withdrawn, let last = shown.last {
                    guard last.isEmpty else { throw refuse("what was shown of a refused reply was not taken back.") }
                    visible.removeLast()
                }
                let whole = expected == nil ? text : received
                let foreign = visible.contains { state in
                    if let states { return !states.contains { same($0,state) } }
                    return state.isEmpty || !begins(whole,state)
                }
                if foreign { throw refuse("a text was shown that the stream did not hold.") }
                if expected == nil {
                    guard let last = shown.last, same(last,text) else { throw refuse("the last text shown is not the complete reply.") }
                }
                if result == "limit" {
                    guard let last = shown.last, same(last,received) else { throw refuse("the words before the limit were not all shown.") }
                }
                if size == 1, visible.count > 1 { early = true }
            }
            let quiet = received.isEmpty && expected != nil
            try check(early || quiet,"shared stream \(name): \(result) at every read size, with text shown before the end and never words from outside the answer")
        }
        try check(service.active == 0 && mock.active == 0 && !claude.isBusy,"shared streams: no request is left open")
    }

    /// Everything above, in its own launch of the app.
    static func run(_ v: Viewer) async throws {
        try eventChecks()
        try claudeEventChecks()
        try workIQEventChecks()
        try await transportChecks()
        try await claudeClientChecks()
        try await copilotClientChecks()
        try await sharedStreamChecks()
        try await appChecks(v)
    }
}
