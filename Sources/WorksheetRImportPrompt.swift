import Cocoa

/// A worksheet import choice shared by the internal R console and an external R application
/// (the shared worksheet R rules, section 1).
@MainActor
final class WorksheetRImportPrompt: NSObject {
    struct Option {
        let range: String
        let rowCount: Int
        let columnCount: Int
        let suggestHeadings: Bool
        /// The rows and columns among the cells chosen that are hidden, by hand or by a filter, and so are left out.
        let hiddenRows: Int, hiddenColumns: Int

        init?(_ object: [String: Any]?) {
            guard let object,
                  let range = object["range"] as? String,
                  !range.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                  let rows = Self.positiveInteger(object["rowCount"]),
                  let columns = Self.positiveInteger(object["columnCount"]) else { return nil }
            self.range = range
            rowCount = rows
            columnCount = columns
            suggestHeadings = object["suggestHeadings"] as? Bool ?? false
            hiddenRows = Self.positiveInteger(object["hiddenRows"]) ?? 0
            hiddenColumns = Self.positiveInteger(object["hiddenColumns"]) ?? 0
        }

        private static func positiveInteger(_ value: Any?) -> Int? {
            guard let number = value as? NSNumber,
                  CFGetTypeID(number) != CFBooleanGetTypeID(),
                  let integer = Int(exactly: number.doubleValue), integer > 0 else { return nil }
            return integer
        }

        /// "A1:C5 (4 rows × 3 columns, 1 hidden row left out)": the cells as they were chosen, and what R gets of them, which is
        /// what an analysis reads.
        fileprivate var detail: String {
            let hidden = [(hiddenRows, "hidden row"), (hiddenColumns, "hidden column")].filter { $0.0 > 0 }.map { Self.count($0.0, $0.1) }
            return "\(range) (\(Self.count(rowCount, "row")) × \(Self.count(columnCount, "column"))"
                + (hidden.isEmpty ? "" : ", " + hidden.joined(separator: " and ") + " left out") + ")"
        }

        /// "1 row", "1,048,576 rows": digits with commas, whatever the user's locale (rule 1.4).
        static func count(_ value: Int, _ noun: String) -> String {
            var digits = String(value), groups = ""
            while digits.count > 3 { groups = "," + digits.suffix(3) + groups; digits.removeLast(3) }
            return digits + groups + " " + noun + (value == 1 ? "" : "s")
        }
    }

    enum Scope: String { case entire, selected, none }

    /// How the copied cells arrive in R (rules 1.6, 5.2, 5.3 and 5.6), in the order the prompt shows them. The raw value
    /// is the name the choice is remembered by: that of the shared worksheet R examples, as on Windows.
    enum Format: String, CaseIterable {
        case both = "both", dataFrame = "data frame", list = "list"

        var label: String {
            switch self {
            case .both: return "Both (data frame and list of vectors)"
            case .dataFrame: return "Data frame (keep rows aligned)"
            case .list: return "List of vectors (independent samples)"
            }
        }

        /// The hint shown under the choice while it is chosen, when it has one.
        var hint: String? {
            switch self {
            case .both: return "Also gives worksheet_columns, the list of vectors without missing values."
            case .dataFrame: return nil
            case .list: return "Missing values are removed separately from each vector."
            }
        }
    }

    /// Where the "Import as" choice is kept between prompts (rule 1.6): the user's preferences, under the name Windows
    /// keeps it by. A check puts its own store in its place, so that it need not use the preferences.
    static var formatStore: (read: () -> String?, write: (String) -> Void) = (
        read: { UserDefaults.standard.string(forKey: "WorksheetRImportFormat") },
        write: { UserDefaults.standard.set($0, forKey: "WorksheetRImportFormat") })

    struct Selection {
        let scope: Scope
        let headings: Bool
        let rFriendlyNames: Bool
        let asList: Bool
        /// Both forms: the data frame, and the list of vectors as worksheet_columns (rule 5.6).
        let both: Bool
    }

    let alert = NSAlert()
    let entireButton = NSButton(radioButtonWithTitle: "Entire worksheet", target: nil, action: nil)
    let selectedButton = NSButton(radioButtonWithTitle: "Selected cells", target: nil, action: nil)
    let noneButton = NSButton(radioButtonWithTitle: "No data", target: nil, action: nil)
    let format = NSPopUpButton(frame: .zero, pullsDown: false)
    // The longest hint, so that the sheet is measured with room for whichever is shown.
    let formatHint = NSTextField(labelWithString: Format.both.hint ?? "")
    let headings = NSButton(checkboxWithTitle: "Use the first row as column names", target: nil, action: nil)
    let rFriendlyNames = NSButton(checkboxWithTitle: "Use R-friendly names", target: nil, action: nil)
    private let formatLabel = NSTextField(labelWithString: "Import as:")
    private let entire: Option?
    private let selected: Option?
    private var completion: ((Selection?) -> Void)?
    private(set) var scope: Scope = .none

    static func present(on window: NSWindow, external: Bool, sheet: String, entire: Option?, selected: Option?,
                        selectedReason: String?, completion: @escaping (Selection?) -> Void) {
        let prompt = WorksheetRImportPrompt(external: external, sheet: sheet, entire: entire, selected: selected,
                                            selectedReason: selectedReason)
        prompt.completion = completion
        prompt.alert.beginSheetModal(for: window) { [prompt] response in
            let callback = prompt.completion
            prompt.completion = nil
            if response == .alertFirstButtonReturn, prompt.scope != .none { prompt.rememberFormat() }
            callback?(response == .alertFirstButtonReturn ? prompt.selection : nil)
        }
    }

    /// Why Selected cells cannot be chosen, from the grid's `selectedReason` (rule 1.5).
    static func unavailableSelection(_ reason: String?) -> String {
        switch reason {
        case "shape": return "Selected cells (select one rectangle, or whole columns or rows)"
        case "empty": return "Selected cells (no data in the selection)"
        case "hidden": return "Selected cells (the data in the selection are hidden)"
        default: return "Selected cells (no selection)"
        }
    }

    init(external: Bool, sheet: String, entire: Option?, selected: Option?, selectedReason: String?) {
        self.entire = entire
        self.selected = selected
        super.init()
        alert.messageText = external ? "Open in R or RStudio" : "Open in StatsDirect R"
        // RStudio opens the script in the user's own session, so R+ does not promise a new one (rule 1.2).
        alert.informativeText = entire == nil && selected == nil ? "The worksheet “\(sheet)” has no data to copy."
            : "Choose the data from “\(sheet)” to copy into \(external ? "R" : "the new R session") as worksheet_data."
        alert.alertStyle = .informational
        alert.window.identifier = NSUserInterfaceItemIdentifier("worksheet-r-import")
        let open = alert.addButton(withTitle: "Open")
        open.identifier = NSUserInterfaceItemIdentifier("worksheet-r-open")
        open.setAccessibilityIdentifier("worksheet-r-open")
        let cancel = alert.addButton(withTitle: "Cancel")
        cancel.identifier = NSUserInterfaceItemIdentifier("worksheet-r-cancel")
        cancel.setAccessibilityIdentifier("worksheet-r-cancel")
        cancel.keyEquivalent = "\u{1b}"

        for (button, id, value) in [(entireButton, "worksheet-r-entire", Scope.entire),
                                    (selectedButton, "worksheet-r-selected", Scope.selected),
                                    (noneButton, "worksheet-r-none", Scope.none)] {
            button.identifier = NSUserInterfaceItemIdentifier(id)
            button.setAccessibilityIdentifier(id)
            button.target = self
            button.action = #selector(scopeChanged(_:))
            button.tag = value == .entire ? 0 : value == .selected ? 1 : 2
            button.setContentHuggingPriority(.defaultLow, for: .horizontal)
        }
        entireButton.title = entire.map { "Entire worksheet — \($0.detail)" } ?? "Entire worksheet (no data)"
        selectedButton.title = selected.map { "Selected cells — \($0.detail)" } ?? Self.unavailableSelection(selectedReason)
        entireButton.isEnabled = entire != nil
        selectedButton.isEnabled = selected != nil
        noneButton.state = .on

        format.addItems(withTitles: Format.allCases.map(\.label))
        format.identifier = NSUserInterfaceItemIdentifier("worksheet-r-format")
        format.setAccessibilityIdentifier("worksheet-r-format")
        format.setAccessibilityLabel("Import data as")
        format.setAccessibilityHelp("Choose both forms, a data frame, or a named list containing one vector per worksheet column.")
        // Rule 1.6: the choice made the last time data was copied, and both forms the first time.
        let remembered = Self.formatStore.read().flatMap(Format.init(rawValue:)) ?? .both
        format.selectItem(at: Format.allCases.firstIndex(of: remembered) ?? 0)
        format.target = self
        format.action = #selector(formatChanged(_:))
        let formatRow = NSStackView(views: [formatLabel, format])
        formatRow.spacing = 8
        formatHint.identifier = NSUserInterfaceItemIdentifier("worksheet-r-format-hint")
        formatHint.setAccessibilityIdentifier("worksheet-r-format-hint")
        formatHint.font = .systemFont(ofSize: NSFont.smallSystemFontSize)
        for (button, id) in [(headings, "worksheet-r-headings"), (rFriendlyNames, "worksheet-r-friendly-names")] {
            button.identifier = NSUserInterfaceItemIdentifier(id)
            button.setAccessibilityIdentifier(id)
        }
        headings.target = self
        headings.action = #selector(headingsChanged(_:))
        headings.setAccessibilityHelp("The first row becomes the column names and is excluded from the data.")
        rFriendlyNames.setAccessibilityHelp("Replace spaces with underscores and make the names valid and unique in R.")
        rFriendlyNames.state = .off

        let stack = NSStackView(views: [entireButton, selectedButton, noneButton, formatRow, formatHint, headings, rFriendlyNames])
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 10
        // The hint keeps its line while hidden, so the open sheet never changes size.
        stack.detachesHiddenViews = false
        stack.setCustomSpacing(18, after: noneButton)
        stack.setCustomSpacing(4, after: formatRow)
        stack.edgeInsets = NSEdgeInsets(top: 4, left: 0, bottom: 4, right: 0)
        stack.translatesAutoresizingMaskIntoConstraints = false
        stack.widthAnchor.constraint(equalToConstant: 540).isActive = true
        format.widthAnchor.constraint(greaterThanOrEqualToConstant: 170).isActive = true
        // The alert takes its width from the size the options have when it is given them. Without a size it stays at
        // its narrow default and cuts the options off on both sides.
        stack.setFrameSize(NSSize(width: 540, height: stack.fittingSize.height))
        alert.accessoryView = stack
        updateControls(resetHeadings: true)
        alert.layout()
        alert.window.initialFirstResponder = noneButton
    }

    /// The "Import as" choice as the pop-up shows it.
    var chosenFormat: Format {
        let index = format.indexOfSelectedItem
        return Format.allCases.indices.contains(index) ? Format.allCases[index] : .both
    }

    var selection: Selection {
        let hasData = scope != .none
        let useHeadings = hasData && headings.isEnabled && headings.state == .on
        let chosen = chosenFormat
        return Selection(scope: scope, headings: useHeadings,
                         rFriendlyNames: useHeadings && rFriendlyNames.state == .on,
                         asList: hasData && chosen == .list, both: hasData && chosen == .both)
    }

    /// Keeps the "Import as" choice for the next time the prompt opens (rule 1.6). Called when data is copied.
    func rememberFormat() {
        let chosen = chosenFormat.rawValue
        if Self.formatStore.read() != chosen { Self.formatStore.write(chosen) }
    }

    @objc private func scopeChanged(_ sender: NSButton) {
        let chosen: Scope = sender === entireButton ? .entire : sender === selectedButton ? .selected : .none
        guard sender.isEnabled, chosen != scope else { updateControls(resetHeadings: false); return }
        scope = chosen
        updateControls(resetHeadings: true)
    }

    @objc private func formatChanged(_ sender: NSPopUpButton) {
        updateControls(resetHeadings: false)
    }

    @objc private func headingsChanged(_ sender: NSButton) {
        updateControls(resetHeadings: false)
    }

    private func updateControls(resetHeadings: Bool) {
        entireButton.state = scope == .entire ? .on : .off
        selectedButton.state = scope == .selected ? .on : .off
        noneButton.state = scope == .none ? .on : .off
        let option = scope == .entire ? entire : scope == .selected ? selected : nil
        format.isEnabled = option != nil
        formatLabel.textColor = option == nil ? .disabledControlTextColor : .labelColor
        // The hint of the chosen form, while a form can be chosen (rule 1.6), as on Windows.
        let hint = chosenFormat.hint
        if let hint { formatHint.stringValue = hint }
        formatHint.isHidden = option == nil || hint == nil
        formatHint.textColor = .secondaryLabelColor
        // The first box takes the suggestion each time the data choice changes (rule 1.7). The R-friendly box keeps
        // the user's own tick while the prompt is open; while the first box is unticked it is dimmed and not used.
        headings.isEnabled = (option?.rowCount ?? 0) > 1
        if resetHeadings { headings.state = headings.isEnabled && option?.suggestHeadings == true ? .on : .off }
        rFriendlyNames.isEnabled = headings.isEnabled && headings.state == .on
    }
}
