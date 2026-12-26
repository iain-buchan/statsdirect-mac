import Foundation

/// Builds local R source from saved replies and data snapshots. No access to current documents.
enum ConversationRScript {
    struct Failure: LocalizedError {
        let message: String
        var errorDescription: String? { message }
    }
    /// What a host says when a clicked block is not in its own reading of the saved reply (HOST-CONTRACT.md, Code blocks).
    static let unmatchedNotice = "StatsDirect could not match that code block to the saved reply. Select the code in the conversation and copy it instead."
    /// A completed fenced block of a reply: whether its language is R, the code as the page shows it (leading tabs
    /// as spaces), which is what a click sends, and the code as the reply has it, which is what is opened or copied.
    struct CodeBlock { let r: Bool; let shown: String; let text: String; let firstLine: Int }   // firstLine: among the reply's lines
    struct Block { let code: String }
    /// The completed R blocks of a reply, as they are opened or copied.
    static func blocks(_ markdown: String) -> [Block] { readBlocks(markdown).filter(\.r).map { Block(code:$0.text) } }

    // The reader below mirrors the shared reference, Learning/code-blocks.mjs in the Learning package, line for line;
    // Learning/code-block-examples.json holds the replies that the page, the reference and this reader are tested against.
    // It works on UTF-16 units, as the reference does.
    private typealias Units = [UInt16]
    private static let space: UInt16 = 32, tab: UInt16 = 9, backtick: UInt16 = 96, tilde: UInt16 = 126
    /// marked expands a line's leading tabs before it reads the line: leading spaces, then a run of tabs, four spaces each.
    private static func expandTabs(_ line: Units) -> Units {
        var spaces = 0; while spaces < line.count && line[spaces] == space { spaces += 1 }
        var end = spaces; while end < line.count && line[end] == tab { end += 1 }
        guard end > spaces else { return line }
        return Units(repeating:space,count:spaces + 4 * (end - spaces)) + line[end...]
    }
    /// Removes up to `limit` block-quote markers (spaces, ">", one optional space or tab) from the start of a line.
    private static func unquote(_ line: Units, limit: Int = .max) -> (line: Units, depth: Int) {
        var start = 0, depth = 0
        while depth < limit {
            var i = start; while i < line.count && line[i] == space { i += 1 }
            guard i < line.count && line[i] == 62 else { break }
            i += 1; if i < line.count && (line[i] == space || line[i] == tab) { i += 1 }
            start = i; depth += 1
        }
        return (Units(line[start...]), depth)
    }
    private struct Opener { let indent: Int; let fence: Units; let language: String }
    /// An opening fence: any spaces, then three or more backticks with no backtick in the rest of the line, or three or
    /// more tildes with anything after. It may also sit on a list marker's own line ("- ```r", "1. ```r"); the marker and
    /// the one to four spaces after it then count as indent. The language is the first word of the label.
    private static func opener(_ line: Units) -> Opener? {
        var i = 0; while i < line.count && line[i] == space { i += 1 }
        var marker = i
        if marker < line.count && [45, 42, 43].contains(line[marker]) { marker += 1 }          // - * +
        else {
            var digits = 0; while marker < line.count && digits < 9 && line[marker] >= 48 && line[marker] <= 57 { marker += 1; digits += 1 }
            if digits > 0 && marker < line.count && (line[marker] == 46 || line[marker] == 41) { marker += 1 } else { marker = i }   // . )
        }
        if marker > i {
            var after = marker; while after < line.count && line[after] == space { after += 1 }
            let gap = after - marker
            if gap >= 1 && gap <= 4 && after < line.count && (line[after] == backtick || line[after] == tilde) { i = after }
        }
        guard i < line.count, line[i] == backtick || line[i] == tilde else { return nil }
        let mark = line[i]; var end = i; while end < line.count && line[end] == mark { end += 1 }
        guard end - i >= 3 else { return nil }
        let label = line[end...]
        // The label runs to the end of the line, whatever it holds; a backtick fence's label may not hold a backtick.
        guard !(mark == backtick && label.contains(backtick)) else { return nil }
        // trim() and split(/[ \t]+/, 1) as JavaScript has them.
        let blank: (UInt16) -> Bool = { [9, 10, 11, 12, 13, 32, 0xA0, 0x1680, 0x2028, 0x2029, 0x202F, 0x205F, 0x3000, 0xFEFF].contains($0) || (0x2000...0x200A).contains($0) }
        var first = label.startIndex, last = label.endIndex
        while first < last && blank(label[first]) { first += 1 }
        while last > first && blank(label[last - 1]) { last -= 1 }
        var word = first; while word < last && label[word] != space && label[word] != tab { word += 1 }
        return Opener(indent:i,fence:Units(line[i..<end]),language:String(decoding:label[first..<word],as:UTF16.self).lowercased())
    }
    /// A closing fence, as marked reads it: spaces (at most three more than the opener's indent), the opener's own
    /// fence, any further backticks or tildes, then only spaces.
    private static func closes(_ line: Units,_ open: Opener) -> Bool {
        var spaces = 0; while spaces < line.count && line[spaces] == space { spaces += 1 }
        guard spaces <= open.indent + 3, line[spaces...].starts(with:open.fence) else { return false }
        var i = spaces + open.fence.count
        while i < line.count && (line[i] == backtick || line[i] == tilde) { i += 1 }
        while i < line.count && line[i] == space { i += 1 }
        return i == line.count
    }
    /// The completed blocks of a reply and, when the reply ends inside a block with no closing fence, that block's opener
    /// with the number of quote markers before it.
    private static func read(_ markdown: String) -> (blocks: [CodeBlock], unclosed: (open: Opener, depth: Int)?) {
        let original = splitLines(markdown)
        let lines = original.map(expandTabs)
        var blocks: [CodeBlock] = [], i = 0
        while i < lines.count {
            let quoted = unquote(lines[i])
            guard let open = opener(quoted.line) else { i += 1; continue }
            var shown: [Units] = [], text: [Units] = [], closed = false
            i += 1
            let firstLine = i
            while i < lines.count {
                // A line inside the block loses as many quote markers as its opener had, then the opener's indent,
                // but only when it begins with at least that many spaces; a line indented less is left as it is.
                let rest = unquote(lines[i],limit:quoted.depth).line
                if closes(rest,open) { closed = true; break }
                let indented = rest.count >= open.indent && !rest[..<open.indent].contains { $0 != space }
                let code = indented ? Units(rest[open.indent...]) : rest
                let removed = lines[i].count - code.count
                shown.append(code)
                // The reply's own characters when the removed prefix is literally there; otherwise the shown line.
                text.append(original[i].starts(with:lines[i][..<removed]) ? Units(original[i][removed...]) : code)
                i += 1
            }
            let join: ([Units]) -> String = { $0.map { String(decoding:$0,as:UTF16.self) }.joined(separator:"\n") }
            guard closed else { return (blocks,(open,quoted.depth)) }
            blocks.append(CodeBlock(r:open.language == "r" || open.language == "rscript",shown:join(shown),text:join(text),firstLine:firstLine))
            i += 1
        }
        return (blocks,nil)
    }
    /// The completed fenced blocks of a reply, in order. A block with no closing fence is not returned:
    /// an unfinished streamed block is never offered as complete code.
    static func readBlocks(_ markdown: String) -> [CodeBlock] { read(markdown).blocks }
    /// What to add to a reply that stopped, before the notice that it stopped: nothing when the reply ends outside any
    /// block, and otherwise the line that closes the block it ends inside, so that the notice is not read as code. The line
    /// has "> " for each quote marker of the opener, the opener's indent and the opener's own fence; a line break comes
    /// first unless the reply already ends with one. The Learning page and Windows add the same characters, and the block
    /// then counts as completed. As closingFence in the shared reference; the examples' "stopped" list holds the cases.
    static func closingFence(_ markdown: String) -> String {
        guard let unclosed = read(markdown).unclosed else { return "" }
        let last: UInt16? = markdown.utf16.last
        var closing: String = last == 10 || last == 13 ? "" : "\n"
        closing += String(repeating:"> ",count:unclosed.depth)
        closing += String(repeating:" ",count:unclosed.open.indent)
        closing += String(decoding:unclosed.open.fence,as:UTF16.self)
        return closing
    }
    private static func splitLines(_ markdown: String) -> [Units] {
        // Lines end at CR LF, CR or LF, found unit by unit as the reference finds them. Foundation's own replacing and
        // splitting compare characters, so they missed a line break that a combining mark follows.
        let units = Array(markdown.utf16)
        var original: [Units] = [[]], k = 0
        while k < units.count {
            let unit = units[k]; k += 1
            guard unit == 13 || unit == 10 else { original[original.count - 1].append(unit); continue }
            if unit == 13 && k < units.count && units[k] == 10 { k += 1 }
            original.append([])
        }
        return original
    }
    /// The reply with the two brackets that open [[ ]] together in its R blocks, as on Windows (5.4.1). R has no use for an
    /// opening bracket after another across a space or a line break, so code that splits them cannot run, and joining them
    /// changes no valid code. Copilot wraps long lookups there. Text outside completed R blocks, strings and comments stays as it is.
    static func joinSplitBrackets(_ reply: String) -> String {
        var lines: [Units]?
        // The last block and the last pair first, so that the places still to be read do not move.
        for block in readBlocks(reply).reversed() where block.r {
            let text = Units(block.text.utf16), masked = withoutLiterals(block.text)
            for pair in splitOpening.matches(in:masked,range:NSRange(location:0,length:text.count)).reversed() {
                let from = pair.range.location, second = from + pair.range.length - 1
                var all = lines ?? splitLines(reply)
                let first = block.firstLine + text[..<from].filter { $0 == 10 }.count
                let last = block.firstLine + text[..<second].filter { $0 == 10 }.count
                let start = (text[..<from].lastIndex(of:10) ?? -1) + 1, before = Units(text[start...from])
                // The line in the reply may begin with a list's indent or a quotation mark that the block does not have.
                guard let prefix = (0...max(0,all[first].count - before.count)).first(where:{ all[first][$0...].starts(with:before) }),
                      let rest = first == last ? prefix + second - start : all[last].firstIndex(of:91) else { continue }
                all[first] = Units(all[first][..<(prefix + before.count)]) + Units(all[last][rest...])
                all.removeSubrange((first + 1)..<(last + 1))
                lines = all
            }
        }
        return lines.map { $0.map { String(decoding:$0,as:UTF16.self) }.joined(separator:"\n") } ?? reply
    }
    private static let splitOpening = try! NSRegularExpression(pattern:#"\[\s+\["#)
    /// R code with its strings, quoted names and comments replaced by x's of the same UTF-16 length.
    private static func withoutLiterals(_ code: String) -> String {
        let masked = NSMutableString(string:code)
        for match in literal.matches(in:code,range:NSRange(location:0,length:masked.length)) {
            masked.replaceCharacters(in:match.range,with:String(repeating:"x",count:match.range.length))
        }
        return masked as String
    }
    /// The strings (raw ones too), quoted names and comments of AIQuestionNotes.rTokens, without its other tokens.
    private static let literal = try! NSRegularExpression(pattern:
        #"\b[rR](["'])(-*)(?:\([\s\S]*?\)|\[[\s\S]*?\]|\{[\s\S]*?\})\2\1|#[^\r\n]*|"(?:\\[\s\S]|[^"\\])*(?:"|\z)|'(?:\\[\s\S]|[^'\\])*(?:'|\z)|`(?:\\[\s\S]|[^`\\])*(?:`|\z)"#)
    /// Which block a click means: an index into this reader's list (its R blocks when `rOnly`, else all its blocks), or
    /// -1 for none, when the caller shows `unmatchedNotice` and uses no other block. `shown` is the clicked block's code
    /// as the page shows it.
    ///
    /// Open in R and Run (`rOnly`): `position` is the block's place among the message's R blocks on the page, and
    /// `before` is the code the page shows in each of the message's R blocks before it, in order (learning-v1.1.13).
    /// The R block at `position` is used only when it shows `shown` and each R block before it shows the code at the
    /// same place in `before`, so that the code opened, and the code the script takes from that reply, is the code the
    /// page showed. A page that sends no `before` is matched by position and text alone. The text is never looked for
    /// elsewhere in the reply: with that fallback, a block the page cut short could open a script without the code
    /// between an earlier copy of its text and itself (HOST-CONTRACT.md, Code blocks).
    ///
    /// Copy (not `rOnly`): by text alone, with no position: the first block with that text, when every block with that
    /// text holds the same code of its own, so that which of them is copied cannot matter.
    static func findBlock(_ blocks: [CodeBlock], position: Int, shown: String, rOnly: Bool = true, before: [String]? = nil) -> Int {
        let list = rOnly ? blocks.filter(\.r) : blocks
        // Unit for unit, as the reference compares them; Swift's own == would also accept canonically equivalent text.
        func same(_ a: String, _ b: String) -> Bool { a.utf16.elementsEqual(b.utf16) }
        if !rOnly {
            guard let first = list.firstIndex(where: { same($0.shown, shown) }) else { return -1 }
            return list.allSatisfy { !same($0.shown, shown) || same($0.text, list[first].text) } ? first : -1
        }
        guard list.indices.contains(position), same(list[position].shown, shown) else { return -1 }
        guard let before else { return position }
        guard before.count == position else { return -1 }
        return zip(list, before).allSatisfy { same($0.shown, $1) } ? position : -1
    }
    /// The selected reply determines whose earlier code it can use. Native
    /// conversations mark a change explicitly. Saved Learning entries instead
    /// carry an opaque recipient per turn. Never cross even an A–B–A switch.
    private static func replayStart(_ messages: [[String:String]], at index: Int) -> Int {
        if messages[index]["lessonPrompt"] == "true" { return index }
        let recipient = messages[index]["recipient"]
        guard let boundary = messages.prefix(index).lastIndex(where: {
            $0["aiBoundary"] == "true" || ($0["lessonPrompt"] != "true" && $0["recipient"] != recipient)
        }) else { return 0 }
        return boundary + 1
    }

    static func build(_ messages: [[String:String]], messageIndex: Int, blockIndex: Int = -1,
                      currentReplyOnly: Bool = false) throws -> String {
        guard messages.indices.contains(messageIndex), ["user","assistant"].contains(messages[messageIndex]["role"] ?? "") else {
            throw Failure(message:"Wait for the reply to finish before opening its R code.")
        }
        let selected = blocks(messages[messageIndex]["text"] ?? "")
        guard !selected.isEmpty, blockIndex >= -1, blockIndex < selected.count else { throw Failure(message:"This message contains no completed R code block.") }
        var result = "# AI suggestion — review before running. Nothing has been run automatically.\n"
        if currentReplyOnly {
            let data = messages[messageIndex]["rData"] ?? ""
            result += data.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty
                ? "# No frozen worksheet data was captured for this reply.\n"
                : "# Frozen worksheet data and R code from this reply.\n"
        } else {
            result += "# Source snapshots and earlier R blocks are included in conversation order.\n# Review earlier examples too: running this script runs all included code.\n"
        }
        var previousSource = ""
        func append(_ label: String,_ code: String) throws {
            guard !code.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty else { return }
            guard result.utf8.count + code.utf8.count <= 2_000_000 else { throw Failure(message:"The conversation is too large for one R script. Start a new conversation with the relevant source.") }
            result += "\n# " + label + "\n" + code + "\n"
        }
        let first = currentReplyOnly ? messageIndex : replayStart(messages,at:messageIndex)
        // The keys of the snapshots read so far, against which each block's lookups are checked (Windows 5.4.13, CorrectKeys).
        var keys: [String] = []
        for i in first...messageIndex {
            let message = messages[i], source = message["rSource"] ?? ""
            if !source.isEmpty && source != previousSource { try append("Source script snapshot shared for this question",source); previousSource = source }
            try append("Worksheet values read for this reply (fixed snapshot)",message["rData"] ?? "")
            addKeys(&keys,message["rData"] ?? "")
            guard ["user","assistant"].contains(message["role"] ?? "") else { continue }
            let code = blocks(message["text"] ?? "")
            for b in 0..<(i == messageIndex && blockIndex >= 0 ? blockIndex + 1 : code.count) {
                try append((i == messageIndex ? "Selected message" : "Earlier conversation") + " — R block \(b + 1)",
                           correctedKeys(code[b].code,keys:keys))
            }
        }
        return result
    }
    /// Restore only app-generated data bindings, then evaluate the selected reply's R code in an existing session.
    static func executionCode(_ messages: [[String:String]], messageIndex: Int, blockIndex: Int = -1) throws -> String {
        guard messages.indices.contains(messageIndex), messages[messageIndex]["role"] == "assistant",
              messages[messageIndex]["incomplete"] != "true" else {
            throw Failure(message:"Wait for the reply to finish before running its R code.")
        }
        let completed = blocks(messages[messageIndex]["text"] ?? "")
        guard !completed.isEmpty, blockIndex >= -1, blockIndex < completed.count else {
            throw Failure(message:"This reply contains no completed R code block.")
        }
        let code = (blockIndex == -1 ? completed : [completed[blockIndex]]).map(\.code)
        guard code.contains(where:{!$0.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty}) else {
            throw Failure(message:"This reply contains no R code to run.")
        }
        let first = replayStart(messages,at:messageIndex)
        let replies = messages[first...messageIndex].filter { $0["role"] == "assistant" && $0["incomplete"] != "true" }
        let bindings = replies.compactMap { $0["rData"] }.filter { !$0.isEmpty }
        var keys: [String] = []
        for binding in bindings { addKeys(&keys,binding) }
        let parts = bindings + code.map { correctedKeys($0,keys:keys) }
        let size = parts.reduce(0) { $0 + $1.utf8.count + 2 }
        guard size <= 2_000_000, !parts.contains(where:{$0.utf8.contains(0)}) else {
            throw Failure(message:"This R submission is too large or contains a null character.")
        }
        return parts.joined(separator:"\n\n")
    }
    // MARK: Copy (as Windows 5.4.10 copies)

    /// A snapshot's key as `dataset` writes it: a UUID on the Mac, 32 hexadecimal digits on Windows.
    private static let snapshotKey = #"(?:[a-f0-9]{32}|[0-9A-Fa-f]{8}(?:-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12})"#
    /// R's comments, strings (raw ones too) and quoted names, as Windows' QuestionLines.RLiteralOrComment reads them.
    private static let literalOrComment = try! NSRegularExpression(pattern:
        #"#[^\r\n]*|\b[rR](?<quote>["'])(?<dashes>-*)(?:\((?s:.*?)\)|\[(?s:.*?)\]|\{(?s:.*?)\})\k<dashes>\k<quote>|(?<quoted>"(?:\\[\s\S]|[^"\\])*"|'(?:\\[\s\S]|[^'\\])*')|`(?:\\[\s\S]|[^`\\])*`|["'`][\s\S]*\z"#)
    private static let quotedSnapshotKey = try! NSRegularExpression(pattern: #"\A(["'])"# + snapshotKey + #"\1\z"#)
    /// The white space .NET's \s matches, which Windows' reading allows around the brackets.
    private static let lookupSpace = #"[\f\n\r\t\u000B\u0085\p{Z}]*"#
    private static let snapshotLookup = try! NSRegularExpression(pattern:
        #"\.statsdirect_data(?:"# + lookupSpace + #"\[\["# + lookupSpace + #"(["'])("# + snapshotKey + #")\1"# + lookupSpace + #"\]"# + lookupSpace + #"\])?"#)
    private static let snapshotOpening = "if (!exists(\".statsdirect_data\", inherits = FALSE)) .statsdirect_data <- list()\n"
    private static let snapshotDefinition = try! NSRegularExpression(pattern:
        #"(?:\A|(?<=\n))\.statsdirect_data\[\[(["'])("# + snapshotKey + #")\1\]\] <- "#)

    /// Which worksheet snapshots the code names, as Windows' ReferencedDatasets reads it. Snapshots are narrowed only when
    /// the code names them directly by quoted keys: positional indexing, or a lookup such as get(".statsdirect_data"), can
    /// depend on the whole list, and then `usesData` is true with no key. A key in a comment is not a reference.
    static func referencedDatasets(_ blocks: [String]) -> (usesData: Bool, ids: Set<String>) {
        var ids = Set<String>()
        for block in blocks where block.contains(".statsdirect_data") {
            let code = NSMutableString(string: block)
            let tokens = literalOrComment.matches(in: block, range: NSRange(location: 0, length: code.length))
            // The last token first, so that the places still to be read do not move.
            for token in tokens.reversed() {
                let text = (block as NSString).substring(with: token.range)
                let isKey = token.range(withName: "quoted").location != NSNotFound
                    && quotedSnapshotKey.firstMatch(in: text, range: NSRange(location: 0, length: token.range.length)) != nil
                if isKey { continue }
                let kept = !text.hasPrefix("#") && text.contains(".statsdirect_data")
                code.replaceCharacters(in: token.range, with: kept ? " .statsdirect_data " : " ")
            }
            for match in snapshotLookup.matches(in: code as String, range: NSRange(location: 0, length: code.length)) {
                let key = match.range(at: 2)
                guard key.location != NSNotFound else { return (true, []) }
                ids.insert(code.substring(with: key))
            }
        }
        return (!ids.isEmpty, ids)
    }

    // MARK: A miscopied snapshot key (Windows 5.4.13, ConversationRScript.CorrectKeys)

    /// The comment line above a block of R code in which a miscopied key was put right.
    static let correctedNotice = "# Corrected here: the assistant miscopied the name of the worksheet values that this code reads."
    /// A lookup of the worksheet values by a quoted name, as Windows' Lookup reads it.
    private static let keyLookup = try! NSRegularExpression(pattern:
        #"\.statsdirect_data"# + lookupSpace + #"\[\["# + lookupSpace + #"(["'])([^"'\\\r\n]{1,64})\1"# + lookupSpace + #"\]"# + lookupSpace + #"\]"#)

    /// Adds the keys that a reply's fixed worksheet values define.
    static func addKeys(_ keys: inout [String], _ rData: String) {
        for piece in snapshots(rData) {
            if let id = piece.id, !keys.contains(id) { keys.append(id) }
        }
    }
    /// A key without what says nothing about which key is meant: capitals, a GUID's dashes and braces, and spaces.
    private static func plainKey(_ key: String) -> [UInt16] {
        let dropped: [UInt16] = [45, 123, 125, 32]
        return key.utf16.filter { !dropped.contains($0) }.map { (65...90).contains($0) ? $0 + 32 : $0 }
    }
    /// How many characters must be dropped, added or changed to make one text of the other; a difference in length of more
    /// than three is not counted further.
    private static func slips(_ a: [UInt16], _ b: [UInt16]) -> Int {
        guard abs(a.count - b.count) <= 3 else { return Int.max }
        var previous: [Int] = Array(0...b.count)
        for i in a.indices {
            var current: [Int] = [i + 1] + Array(repeating: 0, count: b.count)
            for j in b.indices {
                let changed: Int = previous[j] + (a[i] == b[j] ? 0 : 1)
                current[j + 1] = min(min(current[j], previous[j + 1]) + 1, changed)
            }
            previous = current
        }
        return previous[b.count]
    }
    /// The snapshot key that a written key means, or nil when it is one of the keys already, or could mean none or two.
    private static func meant(_ written: String, _ keys: [String]) -> String? {
        if keys.contains(written) { return nil }
        let plain = plainKey(written)
        guard plain.count >= 8 else { return nil }
        var meant: String? = nil
        for key in keys {
            // The Mac writes a key as a UUID in capitals with dashes, Windows as 32 digits: both are compared plain.
            let whole = plainKey(key)
            if !whole.starts(with: plain) && slips(plain, whole) > 3 { continue }
            if meant != nil { return nil }
            meant = key
        }
        return meant
    }
    /// The code with the key of a worksheet lookup put right where the assistant miscopied it, under a line that says so:
    /// at Open in R, Run and Copy, where a reply's code leaves the conversation (the saved reply is not changed). A key
    /// means nothing to read, and an assistant now and then drops or changes a character of it (the real Microsoft Copilot
    /// on Windows, 22 December 2026): the lookup then gives NULL and the script stops far from the cause. A key that is none
    /// of the snapshots' keys is put right only when exactly one of them can be meant: that key in other capitals or with or
    /// without a GUID's dashes and braces, its beginning of eight characters or more, or the key with up to three characters
    /// dropped, added or changed. Every other key, a lookup by position and all other code are left as they are.
    static func correctedKeys(_ code: String, keys: [String]) -> String {
        guard !keys.isEmpty, code.contains(".statsdirect_data") else { return code }
        let text = NSMutableString(string: code)
        var changed = false
        // The last lookup first, so that the places still to be read do not move.
        for lookup in keyLookup.matches(in: code, range: NSRange(location: 0, length: text.length)).reversed() {
            let written = lookup.range(at: 2)
            guard let key = meant(text.substring(with: written), keys) else { continue }
            text.replaceCharacters(in: written, with: key)
            changed = true
        }
        return changed ? correctedNotice + "\n" + (text as String) : code
    }

    /// A reply's worksheet snapshots, one piece of R code for each as `dataset` writes them, each with the key it defines.
    static func snapshots(_ rData: String) -> [(id: String?, code: String)] {
        let text = rData as NSString, openingLength = (snapshotOpening as NSString).length
        var pieces: [(id: String?, code: String)] = [], start = 0
        func find(_ needle: String, from: Int) -> Int {
            text.range(of: needle, options: .literal, range: NSRange(location: from, length: text.length - from)).location
        }
        while start < text.length {
            let opening = find(snapshotOpening, from: start)
            let next = opening == NSNotFound ? NSNotFound : find(snapshotOpening, from: opening + openingLength)
            var end = next == NSNotFound ? text.length : next
            if next != NSNotFound {
                // The comment about the rows read, when there is one, is the line before the next snapshot and belongs to it.
                let before = text.range(of: "\n", options: [.backwards, .literal], range: NSRange(location: 0, length: max(next - 2, 0) + 1)).location
                let line = before == NSNotFound ? 0 : before + 1
                if line > start, text.substring(with: NSRange(location: line, length: next - line)).hasPrefix("# Check the rows. ") { end = line }
            }
            let code = text.substring(with: NSRange(location: start, length: end - start))
            if !code.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                let key = snapshotDefinition.firstMatch(in: code, range: NSRange(location: 0, length: end - start))
                pieces.append((key.map { (code as NSString).substring(with: $0.range(at: 2)) }, code))
            }
            start = end
        }
        return pieces
    }

    /// The code as a Copy button puts it on the clipboard. Code that reads worksheet values through .statsdirect_data has
    /// the fixed values read in this conversation before it, so that it runs wherever it is pasted: the snapshots it names
    /// by their quoted keys, or every one when it reads the list another way. Other code is copied as it is.
    static func forClipboard(_ messages: [[String:String]], messageIndex: Int, code: String) -> String {
        var (usesData, ids) = referencedDatasets([code])
        guard usesData, messages.indices.contains(messageIndex) else { return code }
        let first = replayStart(messages, at: messageIndex)
        // A miscopied key is put right, so that the snapshot it means is the one that goes with the code (Windows 5.4.13).
        var keys: [String] = []
        for i in first...messageIndex { addKeys(&keys, messages[i]["rData"] ?? "") }
        let corrected = correctedKeys(code, keys: keys)
        if corrected != code { ids = referencedDatasets([corrected]).ids }
        let code = corrected
        var data = "", copied = Set<String>()
        for i in first...messageIndex {
            for (id, snapshot) in snapshots(messages[i]["rData"] ?? "") {
                // A piece that does not show which snapshot it defines is kept: leaving it out could leave the code without its data.
                if let id {
                    guard ids.isEmpty || ids.contains(id) else { continue }
                    guard copied.insert(id).inserted else { continue }
                }
                var piece = Substring(snapshot)
                while piece.last == "\n" { piece.removeLast() }
                data += piece + "\n"
            }
        }
        return data.isEmpty ? code : "# Worksheet values read for this code (fixed snapshot)\n" + data + "\n" + code
    }

    /// Text as an R string literal (worksheet R rules, 3.10). R strings cannot hold NUL, so it is refused, scalar by scalar.
    /// Control characters, and the bidi controls U+202A to U+202E and U+2066 to U+2069, which R refuses raw in a string
    /// ("bidi formatting not allowed"), are written as \u escapes; R reads every escape back as the same character.
    static func quote(_ text: String) throws -> String {
        var result = "\""
        for c in text.unicodeScalars {
            switch c.value {
            case 0: throw Failure(message:"The worksheet contains a null character that R strings cannot represent.")
            case 34: result += "\\\""
            case 92: result += "\\\\"
            case 10: result += "\\n"
            case 13: result += "\\r"
            case 9: result += "\\t"
            case 1..<32, 127...159, 0x202A...0x202E, 0x2066...0x2069: result += String(format:"\\u%04x",c.value)
            default: result.unicodeScalars.append(c)
            }
        }
        return result + "\""
    }
    /// Removes what a worksheet read carries for this Mac only (each column's rText, for the R binding, and the names of the hidden
    /// rows, for the receipt) before it goes to an AI provider.
    /// A column whose numbers all have a percentage format goes to a provider that is sent the cells with the question
    /// as "unit":"percent","valuesAreFractions":true, so that 0.25 is read as 25% (Windows 5.4.13, WorksheetValueFormat.Project).
    /// ChatGPT, which reads cells itself, has no unit, as on Windows.
    static func removeLocalFields(_ data: inout [String:Any], units: Bool = false) {
        data.removeValue(forKey: "hiddenRowNames")
        guard let columns = data["columns"] as? [[String:Any]] else { return }
        data["columns"] = columns.map { column in
            var column = column
            column.removeValue(forKey: "rText")
            column.removeValue(forKey: "valuesAreFractions")
            if units, column["unit"] as? String == "percent" { column["valuesAreFractions"] = true }
            else { column.removeValue(forKey: "unit") }
            return column
        }
    }
    static func literal(_ value: Any) throws -> String {
        if value is NSNull { return "NA" }
        let text = value as? String ?? String(describing:value)
        // Only decimal numeric syntax is executable; worksheet text is always quoted.
        let clean = text.trimmingCharacters(in:.whitespacesAndNewlines)
        if clean.range(of:"^[+-]?(?:[0-9]+(?:\\.[0-9]*)?|\\.[0-9]+)(?:[eE][+-]?[0-9]+)?$",options:.regularExpression) != nil,
           let number = Double(clean), number.isFinite { return clean }
        return try quote(text)
    }
    static func dataset(_ data: [String:Any]) throws -> String {
        guard let id = data["datasetId"] as? String, let columns = data["columns"] as? [[String:Any]], !columns.isEmpty else { throw Failure(message:"The worksheet snapshot is unavailable.") }
        var values: [String] = [], names: [String] = []
        for column in columns {
            guard let index = column["index"] as? Int, let cells = column["values"] as? [Any] else { throw Failure(message:"The worksheet snapshot is incomplete.") }
            // A column with any cell that is not a number is character, every value quoted, as the worksheet's own route to R
            // makes it: text such as 01, 1 and 001 stays three categories (Grid/tutor-data.mjs rText).
            let text = column["rText"] as? Bool == true
            values.append("  c(" + (try cells.map { text && !($0 is NSNull) ? try quote($0 as? String ?? String(describing: $0)) : try literal($0) }).joined(separator:", ") + ")")
            names.append(try quote("column_\(index)"))
        }
        let hidden = (data["hiddenLeftOut"] as? String).map { "# " + $0 + "\n" } ?? ""
        return hidden + "if (!exists(\".statsdirect_data\", inherits = FALSE)) .statsdirect_data <- list()\n.statsdirect_data[[" + (try quote(id)) + "]] <- setNames(list(\n" + values.joined(separator:",\n") + "\n), c(" + names.joined(separator:", ") + "))\n"
    }
}
