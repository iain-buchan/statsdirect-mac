import Cocoa
import WebKit

@MainActor private extension WorksheetPageSettings {
    // Base each job on the Mac's paper size without altering shared print defaults.
    func printInfo() throws -> NSPrintInfo {
        let info = NSPrintInfo.shared.copy() as! NSPrintInfo
        info.orientation = landscape ? .landscape : .portrait
        guard fits(width: info.paperSize.width, height: info.paperSize.height) else {
            throw LegacyReportError("The margins leave no room on this paper. Reduce them in Page Setup.")
        }
        let margins = paperMargins
        info.topMargin = margins.top
        info.bottomMargin = margins.bottom
        info.leftMargin = margins.left
        info.rightMargin = margins.right
        return info
    }

    /// Edit the same fields as the Windows worksheet setup. Paper and printer
    /// are chosen in the Mac print sheet, never stored in a workbook.
    func prompt(for sheet: String, on window: NSWindow) async -> WorksheetPageSettings? {
        let alert = NSAlert()
        alert.messageText = "Page Setup"
        alert.informativeText = "Set the orientation and margins for \(sheet). StatsDirect reserves at least ¼ inch at the top and bottom for the page heading and number."
        let orientation = NSPopUpButton(frame: .zero, pullsDown: false)
        orientation.addItems(withTitles: ["Portrait", "Landscape"])
        orientation.selectItem(at: landscape ? 1 : 0)
        orientation.setAccessibilityLabel("Orientation")
        let black = NSButton(checkboxWithTitle: "Black and white", target: nil, action: nil)
        black.state = blackAndWhite ? .on : .off
        let sides = ["top", "bottom", "left", "right"]
        var inputs = [NSTextField]()
        var rows: [[NSView]] = [[NSTextField(labelWithString: "Orientation"), orientation]]
        for (side, value) in zip(sides, [top, bottom, left, right]) {
            let field = NSTextField(string: Self.marginText(value))
            field.setAccessibilityLabel(side.capitalized + " margin in inches")
            field.widthAnchor.constraint(equalToConstant: 100).isActive = true
            inputs.append(field)
            rows.append([NSTextField(labelWithString: side.capitalized + " (inches)"), field])
        }
        let grid = NSGridView(views: rows)
        grid.rowAlignment = .firstBaseline
        grid.columnSpacing = 12
        grid.rowSpacing = 8
        let stack = NSStackView(views: [grid, black])
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 12
        stack.frame.size = stack.fittingSize
        alert.accessoryView = stack
        alert.addButton(withTitle: "OK")
        alert.addButton(withTitle: "Cancel").keyEquivalent = "\u{1b}"
        while await alert.beginSheetModal(for: window) == .alertFirstButtonReturn {
            var answer: [String:Any] = ["orientation": orientation.indexOfSelectedItem == 1 ? "landscape" : "portrait",
                                        "blackAndWhite": black.state == .on]
            for (side, field) in zip(sides, inputs) {
                answer[side] = Self.parseMargin(field.stringValue)
            }
            do {
                let result = try Self(answer)
                _ = try result.printInfo()
                return result
            } catch {
                alert.informativeText = error.localizedDescription
            }
        }
        return nil
    }
}

extension Viewer {
    private func canPrepareWorksheet(_ doc: Document) -> Bool {
        active === doc && doc.kind == "grid" && !doc.gridUnavailable && !doc.fileBusy &&
        !doc.web.isLoading && window.attachedSheet == nil && NSApp.modalWindow == nil
    }

    func worksheetPageSetup(_ doc: Document) {
        guard canPrepareWorksheet(doc) else { return }
        Task { @MainActor in
            do {
                let raw = try await doc.web.evaluateJavaScript("window.statsDirectGrid.readPageSetup()")
                guard canPrepareWorksheet(doc) else { return }
                guard var request = raw as? [String:Any], let fields = request["pageSetup"] as? [String:Any],
                      let sheet = request["sheetName"] as? String else { throw WorksheetPageSettings.Invalid() }
                guard request["locked"] as? Bool == false else { throw LegacyReportError("This worksheet is locked.") }
                let original = try WorksheetPageSettings(fields)
                guard let edited = await original.prompt(for: sheet, on: window), edited != original,
                      active === doc, !doc.gridUnavailable, !doc.fileBusy else { return }
                request["pageSetup"] = edited.fields
                // The grid checks the same sheet and workbook revision, and
                // records all changes in one Undo step only after OK.
                let ok = try await doc.web.callAsyncJavaScript("return window.statsDirectGrid.applyPageSetup(settings)",
                                                               arguments: ["settings":request], in: nil, contentWorld: .page)
                guard ok as? Bool == true else { throw LegacyReportError("Open Page Setup again to apply your changes.") }
                doc.worksheetPrintInfo = try edited.printInfo()
            } catch {
                if active === doc { showError(javaScriptMessage(error)) }
            }
        }
    }

    /// Both Print and Print Preview show the Mac print sheet. It paginates
    /// the printable snapshot before the user chooses Print, PDF or Cancel.
    func worksheetPrintPreview(_ doc: Document) {
        guard canPrepareWorksheet(doc) else { return }
        Task { @MainActor in
            do {
                let raw = try await doc.web.evaluateJavaScript("""
                (() => {
                  const grid = window.statsDirectGrid;
                  return {html:grid.printHTML(), settings:grid.readPageSetup().pageSetup};
                })()
                """)
                guard canPrepareWorksheet(doc) else { return }
                guard let snapshot = raw as? [String:Any], let html = snapshot["html"] as? String,
                      let fields = snapshot["settings"] as? [String:Any] else { throw WorksheetPageSettings.Invalid() }
                let settings = try WorksheetPageSettings(fields)
                let info = try settings.printInfo()
                let version = doc.gridVersion
                let page = try await DocumentPrintView.load(html: settings.printableHTML(html), title: printTitle(doc))
                guard canPrepareWorksheet(doc) else { return }
                guard doc.gridVersion == version else { throw LegacyReportError("The worksheet changed. Open Print Preview again.") }
                doc.worksheetPrintInfo = info
                page.print(in: window, worksheet: info)
            } catch {
                if active === doc { showError("The worksheet could not be printed. " + javaScriptMessage(error)) }
            }
        }
    }
}
