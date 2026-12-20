import Foundation
import UniformTypeIdentifiers

// StatsDirect R session files (<name>.sdrsession), format version 1, shared with Windows 5.4.10, which is the master of the
// format. A session holds the Script, the Console's entries and charts, R's variables and, for a script that reads a
// worksheet data file, that file. The archive itself is read and written by the engine (FullEngine/RSessionFile.cs); this
// file holds what the native host adds: the console entries as the file lists them, the session's own description, the
// code StatsDirect runs at R's prompt to save and load the variables, the list of files this Mac wrote, and the rewriting
// of a script's data file name.

/// What a session file holds for the console that opens it.
struct RSessionContents {
    var savedUtc: String?
    var entries: [[String: Any]]
    /// R's variables, copied out of the file; nil when the file has none or they are not to be loaded.
    var workspace: URL?
    /// The file has variables and the user chose to open it without them.
    var variablesDeclined = false
    /// The packages the session had attached, newest first, as `.packages()` gave them.
    var packages: [String]
    /// The R that saved the session, or "" where the file does not say.
    var rVersion: String
}

struct RSessionFailure: LocalizedError {
    let message: String
    var errorDescription: String? { message }
}

enum RSessionFormat {
    static let fileExtension = "sdrsession"
    static var contentType: UTType { UTType(filenameExtension: fileExtension, conformingTo: .data) ?? .data }
    static let typeName = "StatsDirect R session"
    /// Shown in the Console when Save meets an R that is not idle at its prompt (the words are Windows').
    static let busyNotice = "R is busy or is waiting for an answer. Finish or stop that command first."
    static let dataMarker = "# StatsDirect worksheet data: "
    /// The entry that holds a script's worksheet data, and the bare name the script reads it by inside a session file.
    static let dataEntry = "script.worksheet-data.csv"
    static let entryLimit = 500
    static let chartLimit = 20 * 1024 * 1024

    static func isLetter(_ byte: UInt8) -> Bool {
        let upper: Bool = byte >= 65 && byte <= 90
        let lower: Bool = byte >= 97 && byte <= 122
        return upper || lower
    }
    static func isDigit(_ byte: UInt8) -> Bool { byte >= 48 && byte <= 57 }
    /// The names an R package can have, of those given, each once (the engine's reader applies the same rule).
    static func packageNames(_ names: [String]) -> [String] {
        var kept: [String] = []
        for name in names {
            let bytes: [UInt8] = Array(name.utf8)
            guard let first = bytes.first, isLetter(first), bytes.count <= 100 else { continue }
            var plain = true
            for byte in bytes where !isLetter(byte) && !isDigit(byte) && byte != 46 { plain = false }
            if plain, !kept.contains(name), kept.count < 500 { kept.append(name) }
        }
        return kept
    }

    /// The Console's entries as its page holds them (snapshot().transcript), as console.json lists them, with the chart
    /// each chart entry names. A question R asked and the answer typed are one input entry whose prompt is the question;
    /// text R wrote in pieces is one output entry; each chart appears once, as it last was. `chart` gives the picture of
    /// a plot (by "id:revision") and its kind, or nil for one that cannot be saved.
    static func consoleEntries(_ transcript: [[String: Any]], chart: (String) -> (file: URL, mime: String)?) -> (entries: [[String: Any]], charts: [(entry: String, file: URL)]) {
        var questions: [String: String] = [:], answered = Set<String>(), latest: [String: Int] = [:]
        for item in transcript {
            if item["kind"] as? String == "plot", let id = item["plotId"] as? String, let revision = item["revision"] as? Int {
                latest[id] = max(latest[id] ?? revision, revision)
            }
            guard let id = item["requestId"] as? String else { continue }
            if item["kind"] as? String == "question" { questions[id] = item["text"] as? String ?? "" }
            else if item["kind"] as? String == "input" { answered.insert(id) }
        }
        var entries: [[String: Any]] = [], charts: [(entry: String, file: URL)] = [], runs: [String: Int] = [:]
        func run(_ item: [String: Any]) -> Int? {
            guard let id = item["commandId"] as? String, !id.isEmpty else { return nil }
            if runs[id] == nil { runs[id] = runs.count + 1 }
            return runs[id]
        }
        for item in transcript {
            if entries.count >= entryLimit { break }
            let text = item["text"] as? String ?? ""
            var entry: [String: Any]
            var number = run(item)
            switch item["kind"] as? String {
            case "question":
                // Shown with its answer below; one that was never answered stays as what R wrote.
                if let id = item["requestId"] as? String, answered.contains(id) { continue }
                if text.isEmpty { continue }
                entry = ["type": "output", "stream": "stdout", "text": text]
            case "input":
                var prompt: String = item["prompt"] as? String ?? "> "
                if let id = item["requestId"] as? String, let asked = questions[id] { prompt = asked }
                entry = ["type": "input", "prompt": prompt, "text": text]
            case "output":
                if text.isEmpty { continue }
                let stream: String = item["stream"] as? String == "stderr" ? "stderr" : "stdout"
                if let last = entries.last, last["type"] as? String == "output", last["stream"] as? String == stream, last["run"] as? Int == number {
                    entries[entries.count - 1]["text"] = (last["text"] as? String ?? "") + text
                    continue
                }
                entry = ["type": "output", "stream": stream, "text": text]
            case "notice":
                if text.isEmpty { continue }
                entry = ["type": "notice", "text": text]
                number = nil
            case "plot":
                guard let id = item["plotId"] as? String, let revision = item["revision"] as? Int, latest[id] == revision,
                      let picture = chart(id + ":" + String(revision)) else { continue }
                let png = picture.mime == "image/png"
                let name = String(format: "charts/%04d", charts.count + 1) + (png ? ".png" : ".svg")
                charts.append((name, picture.file))
                let label: String = item["label"] as? String ?? ""
                entry = ["type": "chart", "entry": name, "mime": png ? "image/png" : "image/svg+xml", "label": label]
            default: continue
            }
            if let number { entry["run"] = number }
            entries.append(entry)
        }
        return (entries, charts)
    }

    /// session.json. `title` is the file's name without its extension, as Windows writes it; `rVersion` is "" when R was
    /// not running, and the session then has no variables.
    static func description(title: String, saved: Date, rVersion: String, packages: [String], workspace: Bool, data: Bool) throws -> String {
        let stamp = ISO8601DateFormatter(); stamp.formatOptions = [.withInternetDateTime]
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? ""
        let r: [String: Any] = ["version": rVersion, "packages": packageNames(packages)]
        let app: [String: Any] = ["platform": "mac", "version": version]
        var object: [String: Any] = ["format": "statsdirect-r-session", "version": 1, "title": title, "app": app, "r": r]
        object["savedUtc"] = stamp.string(from: saved)
        object["script"] = "script.R"; object["console"] = "console.json"
        object["workspace"] = NSNull(); object["data"] = NSNull()
        if workspace { object["workspace"] = "workspace.RData" }
        if data { object["data"] = dataEntry }
        return String(decoding: try JSONSerialization.data(withJSONObject: object, options: [.sortedKeys, .prettyPrinted]), as: UTF8.self)
    }

    /// R's variables as R itself saves them, with its version and the packages it has attached, newest first, as lines
    /// of `facts` (the code is Windows', so that both platforms save the same thing). Every function is named with its
    /// package, so that a variable of the user's with the same name cannot take its place.
    static func saveCode(workspace: URL, facts: URL) -> String {
        let variables: String = RSessionScriptData.literal(workspace.path), lines: String = RSessionScriptData.literal(facts.path)
        return """
        base::invisible(base::local({
          base::save(list = base::ls(base::globalenv(), all.names = TRUE), file = \(variables), envir = base::globalenv(), version = 3)
          base::writeLines(base::enc2utf8(base::c(base::paste(base::R.version$major, base::R.version$minor, sep = "."), base::.packages())), \(lines), useBytes = TRUE)
        }))
        """
    }
    static func saveFacts(_ facts: URL) -> (rVersion: String, packages: [String])? {
        guard let lines = lines(facts), let version = lines.first, !version.isEmpty else { return nil }
        return (version, Array(lines.dropFirst()))
    }

    /// Attaches the packages named in `wanted` that are installed and not attached already, oldest first (the list in
    /// reverse), then loads the variables; `result` gets "loaded", "failed" or "none", this R's version and the packages
    /// that are not installed (Windows' code).
    static func loadCode(wanted: URL, workspace: URL?, result: URL) -> String {
        let names: String = RSessionScriptData.literal(wanted.path), answer: String = RSessionScriptData.literal(result.path)
        var load = "\"none\""
        if let workspace {
            let path: String = RSessionScriptData.literal(workspace.path)
            load = "base::tryCatch({ base::load(" + path + ", envir = base::globalenv()); \"loaded\" }, error = function(e) \"failed\")"
        }
        return """
        base::invisible(base::local({
          wanted <- base::readLines(\(names), warn = FALSE)
          missing <- base::character(0)
          for (p in base::rev(wanted)) {
            if (base::paste0("package:", p) %in% base::search()) next
            ok <- base::suppressWarnings(base::suppressPackageStartupMessages(base::tryCatch(
              base::require(p, character.only = TRUE, quietly = TRUE, warn.conflicts = FALSE), error = function(e) FALSE)))
            if (!base::isTRUE(ok)) missing <- base::c(missing, p)
          }
          loaded <- \(load)
          base::writeLines(base::c(loaded, base::paste(base::R.version$major, base::R.version$minor, sep = "."), missing), \(answer))
        }))
        """
    }
    static func lines(_ file: URL) -> [String]? {
        guard let text = try? String(contentsOf: file, encoding: .utf8) else { return nil }
        var lines = text.replacingOccurrences(of: "\r\n", with: "\n").components(separatedBy: "\n")
        if lines.last == "" { lines.removeLast() }
        return lines.map { $0.trimmingCharacters(in: .whitespaces) }
    }

    /// The notice that follows a saved session's Console: "Saved R session of 20 December 2026, 12:00. Nothing was run again."
    static func openingNotice(savedUtc: String?, now: Date = Date()) -> String {
        var saved = now
        if let savedUtc {
            let plain = ISO8601DateFormatter(); plain.formatOptions = [.withInternetDateTime]
            let fractional = ISO8601DateFormatter(); fractional.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
            if let date = plain.date(from: savedUtc) ?? fractional.date(from: savedUtc) { saved = date }
        }
        // The user's language without their 12-hour preference, which would rewrite HH: the form is Windows' "d MMMM yyyy, HH:mm".
        let form = DateFormatter(); form.locale = Locale(identifier: Locale.current.identifier); form.dateFormat = "d MMMM yyyy, HH:mm"
        return "Saved R session of " + form.string(from: saved) + ". Nothing was run again."
    }
}

/// The session files this Mac wrote, by the SHA-256 of each: a file not on the list asks before its variables are
/// loaded, because loading saved R variables can run code. One list for each user, as on Windows.
enum RSessionTrust {
    static let limit = 5000
    static var file: URL { InteractiveRConsole.supportFolder.appendingPathComponent("R session files.json") }
    static func hashes(in file: URL = file) -> [String] {
        guard let data = try? Data(contentsOf: file), let object = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return [] }
        return (object["sha256"] as? [String] ?? []).filter(isHash)
    }
    static func contains(_ hash: String, in file: URL = file) -> Bool { isHash(hash) && hashes(in: file).contains(hash.lowercased()) }
    static func add(_ hash: String, to file: URL = file) {
        guard isHash(hash) else { return }
        var list = hashes(in: file).filter { $0 != hash.lowercased() }
        list.append(hash.lowercased())
        if list.count > limit { list.removeFirst(list.count - limit) }
        guard let data = try? JSONSerialization.data(withJSONObject: ["sha256": list]) else { return }
        try? FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? data.write(to: file, options: .atomic)
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
    }
    private static func isHash(_ text: String) -> Bool {
        guard text.utf8.count == 64 else { return false }
        for byte in text.utf8 {
            let lower: Bool = byte >= 97 && byte <= 102
            let upper: Bool = byte >= 65 && byte <= 70
            if !RSessionFormat.isDigit(byte) && !lower && !upper { return false }
        }
        return true
    }
}

/// A script's worksheet data file, as Windows writes it: the script begins (after any #! line) with a line naming the
/// file, and its code names the file in string literals. Inside a session file the literals hold the entry's bare name;
/// in the editor they hold the path where this console keeps the file (Windows: WorksheetRImport.RenameInCode).
enum RSessionScriptData {
    /// The script without its marker line, as the editor shows it.
    static func withoutMarker(_ script: String) -> String {
        var lines = script.components(separatedBy: "\n")
        let index = lines.first?.hasPrefix("#!") == true ? 1 : 0
        if index < lines.count, lines[index].hasPrefix(RSessionFormat.dataMarker) { lines.remove(at: index) }
        return lines.joined(separator: "\n")
    }
    /// The script with the marker line that names its data file, as a session file holds it.
    static func withMarker(_ script: String, name: String) -> String {
        var lines = withoutMarker(script).components(separatedBy: "\n")
        lines.insert(RSessionFormat.dataMarker + name, at: lines.first?.hasPrefix("#!") == true ? 1 : 0)
        return lines.joined(separator: "\n")
    }
    /// The text as an R string literal. (RExternalSession.rLiteral writes an unusual path as a call, which the scan below
    /// could not find again when the session is saved.)
    static func literal(_ value: String) -> String {
        var text = "\""
        for scalar in value.unicodeScalars {
            switch scalar.value {
            case 0x22: text += "\\\""
            case 0x5C: text += "\\\\"
            case 1..<0x20, 0x7F...0x9F, 0x202A...0x202E, 0x2066...0x2069: text += "\\u{" + String(scalar.value, radix: 16) + "}"
            default: text.unicodeScalars.append(scalar)
            }
        }
        return text + "\""
    }
    /// The script with every string literal whose value is `value` holding `replacement` instead, in the quotes it had.
    /// Comments, raw strings and quoted names are left as they are, and so is a literal R would refuse.
    static func replacingLiterals(in script: String, valued value: String, with replacement: String) -> String {
        let text = Array(script.unicodeScalars), target = Array(value.utf8)
        let doubled = literal(replacement)
        let single = "'" + String(doubled.dropFirst().dropLast()).replacingOccurrences(of: "'", with: "\\'") + "'"
        var output = String.UnicodeScalarView(), index = 0
        func copy(_ range: Range<Int>) { output.append(contentsOf: text[range]) }
        func isName(_ scalar: Unicode.Scalar) -> Bool { scalar == "." || scalar == "_" || scalar.properties.isAlphabetic || ("0"..."9").contains(scalar) }
        while index < text.count {
            let scalar = text[index]
            if scalar == "#" {
                let end = text[index...].firstIndex(of: "\n") ?? text.count
                copy(index..<end); index = end
            } else if (scalar == "r" || scalar == "R"), index + 1 < text.count, text[index + 1] == "\"" || text[index + 1] == "'",
                      index == 0 || !isName(text[index - 1]), let end = rawStringEnd(text, index) {
                copy(index..<end); index = end
            } else if scalar == "\"" || scalar == "'" || scalar == "`" {
                var end = index + 1
                while end < text.count, text[end] != scalar { end += text[end] == "\\" ? 2 : 1 }
                end = min(end + 1, text.count)
                if scalar != "`", end - index >= 2, text[end - 1] == scalar, literalBytes(text[(index + 1)..<(end - 1)]) == target {
                    output.append(contentsOf: (scalar == "'" ? single : doubled).unicodeScalars)
                } else { copy(index..<end) }
                index = end
            } else { output.append(scalar); index += 1 }
        }
        return String(output)
    }
    /// Where a raw string that starts at `start` ends, or nil when it is not one.
    private static func rawStringEnd(_ text: [Unicode.Scalar], _ start: Int) -> Int? {
        let quote = text[start + 1]
        var index = start + 2, dashes = 0
        while index < text.count, text[index] == "-" { dashes += 1; index += 1 }
        guard index < text.count, let close = ["(": ")", "[": "]", "{": "}"][String(text[index])]?.unicodeScalars.first else { return nil }
        index += 1
        while index < text.count {
            let after = index + 1 + dashes
            if text[index] == close, after < text.count, text[(index + 1)..<after].allSatisfy({ $0 == "-" }), text[after] == quote { return after + 1 }
            index += 1
        }
        return nil
    }
    /// The bytes a string literal's contents stand for, or nil for one R refuses (an unknown escape, or Unicode and byte
    /// escapes together).
    private static func literalBytes(_ body: ArraySlice<Unicode.Scalar>) -> [UInt8]? {
        var bytes: [UInt8] = [], unicode = false, raw = false
        var index = body.startIndex
        func digits(_ maximum: Int, _ radix: Int) -> UInt32? {
            var value: UInt32 = 0, count = 0
            while count < maximum, index < body.endIndex, let digit = Int(String(body[index]), radix: radix) {
                value = value * UInt32(radix) + UInt32(digit); index += 1; count += 1
            }
            return count > 0 ? value : nil
        }
        while index < body.endIndex {
            let scalar = body[index]; index += 1
            guard scalar == "\\" else { bytes.append(contentsOf: Array(String(scalar).utf8)); continue }
            guard index < body.endIndex else { return nil }
            let escape = body[index]; index += 1
            switch escape {
            case "n": bytes.append(0x0A)
            case "r": bytes.append(0x0D)
            case "t": bytes.append(0x09)
            case "b": bytes.append(0x08)
            case "a": bytes.append(0x07)
            case "f": bytes.append(0x0C)
            case "v": bytes.append(0x0B)
            case "\\", "\"", "'", "`", " ": bytes.append(contentsOf: Array(String(escape).utf8))
            case "0"..."7":
                index -= 1
                guard let value = digits(3, 8), value <= 0xFF, value != 0 else { return nil }
                bytes.append(UInt8(value)); raw = true
            case "x":
                guard let value = digits(2, 16), value != 0 else { return nil }
                bytes.append(UInt8(value)); raw = true
            case "u", "U":
                let braced = index < body.endIndex && body[index] == "{"
                if braced { index += 1 }
                guard let value = digits(escape == "u" ? 4 : 8, 16), value != 0, let character = Unicode.Scalar(value) else { return nil }
                if braced { guard index < body.endIndex, body[index] == "}" else { return nil }; index += 1 }
                bytes.append(contentsOf: Array(String(character).utf8)); unicode = true
            default: return nil
            }
            if unicode && raw { return nil }
        }
        return bytes
    }
}
