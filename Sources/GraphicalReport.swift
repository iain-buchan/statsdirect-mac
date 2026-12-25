import Foundation

/// The report item of a diagram: its picture, what the editor's Total effect tab states, and the variables with their worksheet
/// columns (Windows 5.4.15, GraphicalReport.cs). The editor's page sends the picture and the words. Nothing from it reaches a
/// report unchecked or unescaped. It is a picture with notes, not an analysis: the item has no operation and no run record.
enum GraphicalReport {
    static let title = "Graphical model"
    /// The attribute in which a picture carries its diagram. The report editor and StatsDirect for Windows use the same name
    /// (Report/diagram.mjs).
    static let diagramAttribute = "data-statsdirect-diagram"
    static let notAPicture = "The diagram did not produce a picture that a report can take."
    static let malformed = "The diagram's details could not be read. Refresh the diagram and try again."
    static let busy = "Finish what is in progress, then add the diagram to the report."
    static let failed = "The diagram could not be added to the report. Check the report and try again."

    struct Refused: LocalizedError {
        let message: String
        init(_ message: String) { self.message = message }
        var errorDescription: String? { message }
    }

    private static let pictureLimit = 4 * 1024 * 1024
    private static let space = "http://www.w3.org/2000/svg"
    // What the editor draws with. Anything else is not a picture of ours.
    private static let elements: Set<String> = ["svg", "title", "defs", "marker", "g", "rect", "path", "text"]
    private static let attributes: Set<String> = [
        "viewBox", "width", "height", "x", "y", "rx", "d", "id", "class", "fill", "fill-opacity", "stroke", "stroke-width",
        "stroke-opacity", "stroke-dasharray", "transform", "marker-end", "markerWidth", "markerHeight", "markerUnits", "refX", "refY",
        "orient", "text-anchor", "textLength", "lengthAdjust", "font-size", "font-family", "font-weight"
    ]
    private static let roles: Set<String> = ["Exposure", "Outcome", "Unmeasured", "Adjusted", "Measured"]
    private static let marker = "^url\\(#[A-Za-z][\\w-]{0,40}\\)$"
    private static let box = "^0 0 (\\d{1,6}(?:\\.\\d{1,6})?) (\\d{1,6}(?:\\.\\d{1,6})?)$"

    private static func matches(_ text: String, _ pattern: String) -> [String]? {
        guard let expression = try? NSRegularExpression(pattern: pattern) else { return nil }
        let whole = NSRange(location: 0, length: (text as NSString).length)
        guard let found = expression.firstMatch(in: text, range: whole) else { return nil }
        var groups: [String] = []
        for index in 0..<found.numberOfRanges { groups.append((text as NSString).substring(with: found.range(at: index))) }
        return groups
    }

    /// A diagram as a picture carries it, so that it can be opened again from the report: what a diagram file holds, on one line of
    /// plain ASCII. The characters that the report's sanitizers act on are written as JSON escapes, so that no name in a diagram can
    /// cost the picture its diagram (Windows 5.4.19, GraphicalReport.Carried). The numbers stay as the page wrote them.
    static func carried(_ value: Any?) throws -> String {
        guard let text = value as? String, text.utf8.count <= pictureLimit,
              let model = (try? JSONSerialization.jsonObject(with: Data(text.utf8))) as? [String: Any],
              model["format"] as? String == "StatsDirect-DAG" else { throw Refused(malformed) }
        var line = "", quoted = false, afterBackslash = false
        for character in text.unicodeScalars {
            if !quoted {
                if character.properties.isWhitespace { continue }
                quoted = character == "\""
                line.unicodeScalars.append(character)
            } else if character.isASCII && !"<>&'(".unicodeScalars.contains(character) {
                line.unicodeScalars.append(character)
                if afterBackslash { afterBackslash = false }
                else if character == "\\" { afterBackslash = true }
                else if character == "\"" { quoted = false }
            } else {
                for unit in String(character).utf16 { line += String(format: "\\u%04x", Int(unit)) }
            }
        }
        guard line.utf8.count <= pictureLimit else { throw Refused(malformed) }
        return line
    }

    /// The picture as the report takes it: only the editor's own drawing elements, sized, with its corner at 0 0, and the diagram
    /// that it carries (`carried`).
    static func picture(_ value: Any?, carrying diagram: String? = nil) throws -> String {
        guard let markup = value as? String, markup.utf8.count <= pictureLimit,
              !markup.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { throw Refused(notAPicture) }
        // No document type, comment, instruction or marked section, and nothing fetched: one tree of elements and no more.
        guard !markup.contains("<!"), !markup.contains("<?") else { throw Refused(notAPicture) }
        guard let document = try? XMLDocument(xmlString: markup, options: [.nodeLoadExternalEntitiesNever]),
              document.dtd == nil, let root = document.rootElement(), root.localName == "svg" else { throw Refused(notAPicture) }
        var declared = false
        var waiting: [XMLElement] = [root]
        while let element = waiting.popLast() {
            let prefix = element.prefix ?? ""
            guard prefix.isEmpty, let name = element.localName, elements.contains(name) else { throw Refused(notAPicture) }
            // Every element is in the SVG namespace: the only namespace declared anywhere is that one, as the default.
            for declaration in element.namespaces ?? [] {
                let label = declaration.name ?? ""
                guard label.isEmpty, declaration.stringValue == space else { throw Refused(notAPicture) }
                if element === root { declared = true }
            }
            for attribute in element.attributes ?? [] {
                guard let name = attribute.name, attributes.contains(name) else { throw Refused(notAPicture) }
                let value = attribute.stringValue ?? ""
                let reference = value.range(of: "url(", options: .caseInsensitive) != nil || value.contains(":")
                if reference && !(name == "marker-end" && matches(value, marker) != nil) { throw Refused(notAPicture) }
                // A class from the editor's page means nothing in a report, which has styles of its own.
                if name == "class" { element.removeAttribute(forName: name) }
            }
            for child in element.children ?? [] {
                if let inner = child as? XMLElement { waiting.append(inner) }
                else if child.kind != .text { throw Refused(notAPicture) }
            }
        }
        guard declared else { throw Refused(notAPicture) }
        let view = root.attribute(forName: "viewBox")?.stringValue ?? ""
        guard let size = matches(view, box), size.count == 3 else { throw Refused(notAPicture) }
        let width = root.attribute(forName: "width")?.stringValue, height = root.attribute(forName: "height")?.stringValue
        guard width == size[1], height == size[2] else { throw Refused(notAPicture) }
        guard let across = Double(size[1]), let down = Double(size[2]), across >= 1, down >= 1 else { throw Refused(notAPicture) }
        if let diagram, let attribute = XMLNode.attribute(withName: diagramAttribute, stringValue: diagram) as? XMLNode {
            root.addAttribute(attribute)
        }
        return root.xmlString(options: .nodeCompactEmptyElement)
    }

    private static func escaped(_ text: String) -> String {
        var result = text.replacingOccurrences(of: "&", with: "&amp;")
        result = result.replacingOccurrences(of: "<", with: "&lt;")
        result = result.replacingOccurrences(of: ">", with: "&gt;")
        result = result.replacingOccurrences(of: "\"", with: "&quot;")
        return result.replacingOccurrences(of: "'", with: "&#39;")
    }

    private static func words(_ value: Any?, _ limit: Int = 1200) throws -> String {
        guard let text = value as? String, (text as NSString).length <= limit else { throw Refused(malformed) }
        return escaped(text)
    }

    private static func list(_ value: Any?, _ most: Int) throws -> [String] {
        guard let entries = value as? [Any], entries.count <= most else { throw Refused(malformed) }
        return try entries.map { try words($0) }
    }

    private struct Row {
        let name: String, role: String, column: String, heading: String, workbook: String, missing: Bool
    }

    private static func row(_ value: Any) throws -> Row {
        guard let entry = value as? [String: Any], let role = entry["role"] as? String, roles.contains(role),
              let missing = entry["missing"] as? Bool else { throw Refused(malformed) }
        let name = try words(entry["name"])
        let column = try words(entry["column"], 200), heading = try words(entry["heading"], 600)
        let workbook = try words(entry["workbook"], 600)
        guard !name.isEmpty, column.isEmpty == workbook.isEmpty else { throw Refused(malformed) }
        return Row(name: name, role: role, column: column, heading: heading, workbook: workbook, missing: missing)
    }

    /// The item's HTML, from the page's "report" message.
    static func html(_ value: Any?) throws -> String {
        guard let item = value as? [String: Any] else { throw Refused(malformed) }
        var html = "<h2>" + title + "</h2>"
        // The editor's own words for a diagram that was given no name are not a name: such a diagram goes in under the heading alone.
        let name = try words(item["title"], 100)
        if name != "Untitled diagram" { html += "<p><strong>" + name + "</strong></p>" }
        html += "<figure>" + (try picture(item["svg"], carrying: carried(item["diagram"]))) + "</figure>"

        let exposure = try words(item["exposure"]), outcome = try words(item["outcome"])
        if !exposure.isEmpty && !outcome.isEmpty {
            html += "<p>Exposure: <strong>" + exposure + "</strong><br>Outcome: <strong>" + outcome + "</strong></p>"
        }

        guard let sets = item["sets"] as? [Any], sets.count <= 12 else { throw Refused(malformed) }
        if !sets.isEmpty {
            html += "<p>Minimal adjustment sets for the total effect:"
            for set in sets {
                let names = try list(set, 80)
                html += "<br>" + (names.isEmpty ? "No adjustment needed" : names.joined(separator: " + "))
            }
            html += "</p>"
        }

        if let own = item["own"] as? [String: Any] {
            let names = try list(own["names"], 80)
            guard !names.isEmpty else { throw Refused(malformed) }
            let verdict = try words(own["verdict"])
            html += "<p>Adjusted for in this diagram: <strong>" + names.joined(separator: " + ") + "</strong><br>" + verdict + "</p>"
        } else if !(item["own"] is NSNull) { throw Refused(malformed) }

        let unmeasured = try list(item["unmeasured"], 80)
        if !unmeasured.isEmpty { html += "<p>Unmeasured variables: " + unmeasured.joined(separator: ", ") + "</p>" }
        for note in try list(item["notes"], 8) where !note.isEmpty { html += "<p>" + note + "</p>" }

        guard let variables = item["variables"] as? [Any], (1...80).contains(variables.count) else { throw Refused(malformed) }
        let rows = try variables.map { try row($0) }
        var workbooks: [String] = []
        for entry in rows where !entry.column.isEmpty && !workbooks.contains(entry.workbook) { workbooks.append(entry.workbook) }
        html += "<table><tr><th>Variable</th><th>Role</th>"
        if !workbooks.isEmpty { html += "<th>Worksheet column</th><th>Column heading</th>" }
        html += "</tr>"
        for entry in rows {
            html += "<tr><td>" + entry.name + "</td><td>" + entry.role + "</td>"
            if !workbooks.isEmpty {
                var column = "Not linked"
                if !entry.column.isEmpty {
                    let source = workbooks.count > 1 ? entry.workbook + " · " : ""
                    column = source + entry.column + (entry.missing ? " (not found)" : "")
                }
                html += "<td>" + column + "</td><td>" + entry.heading + "</td>"
            }
            html += "</tr>"
        }
        html += "</table>"
        if workbooks.count == 1 { html += "<p>The worksheet columns are in " + workbooks[0] + ".</p>" }
        return html
    }
}
