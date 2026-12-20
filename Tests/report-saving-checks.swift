import Cocoa
import PDFKit

extension ReportExportTests {
    @MainActor static func reportSaving(_ v: Viewer, output: URL) async throws {
        try FileManager.default.createDirectory(at: output, withIntermediateDirectories: true)
        let report = v.makeReport()
        report.reportEntries = [ReportEntry(id: "saving", title: "Saving checks", operation: "", body: "<p>Editable original</p>", record: nil)]
        report.reportRevision = 1
        v.renderReport(report); try await settled(report)
        let remembered = UserDefaults.standard.object(forKey: "reportSaveFormat")
        defer { UserDefaults.standard.set(remembered, forKey: "reportSaveFormat") }
        func wait(_ condition: () -> Bool) async throws {
            for _ in 0..<600 { if condition() { return }; try await Task.sleep(nanoseconds: 25_000_000) }
            precondition(false, "Report save did not finish")
        }
        func write(_ format: ReportFormat, _ name: String) async throws -> URL {
            let url = output.appendingPathComponent(name + "." + format.rawValue)
            var finished = false
            v.writeReport(report, to: url, format: format) { finished = true }
            try await wait { finished && !report.fileBusy }
            precondition(FileManager.default.fileExists(atPath: url.path), "Save must create its file")
            return url
        }
        func picker(_ explicit: ReportFormat?, expected: ReportFormat) async throws {
            v.saveReportAs(report, format: explicit)
            try await wait { v.window.attachedSheet is NSSavePanel }
            let panel = v.window.attachedSheet as! NSSavePanel
            let popup = (panel.accessoryView as? NSStackView)?.views.compactMap { $0 as? NSPopUpButton }.first
            precondition(popup?.titleOfSelectedItem == expected.label && panel.nameFieldStringValue.hasSuffix("." + expected.rawValue), "Save As must offer \(expected.label)")
            panel.cancel(nil)
            try await wait { v.window.attachedSheet == nil }
        }
        for old in ["pdf", "docx"] {
            UserDefaults.standard.set(old, forKey: "reportSaveFormat")
            try await picker(nil, expected: .html)
        }
        try await picker(.pdf, expected: .pdf)
        try await picker(.docx, expected: .docx)
        precondition(report.reportDirty && report.reportFileURL == nil, "Cancelling Save As must preserve the new unsaved report")
        for format in [ReportFormat.pdf, .docx] {
            _ = try await write(format, "new-report-copy")
            precondition(report.reportDirty && report.reportSavedRevision == 0 && report.reportFileURL == nil, "Exporting a new report must not mark its editable contents saved")
        }
        let html = try await write(.html, "editable-report")
        let original = try Data(contentsOf: html)
        precondition(!report.reportDirty && report.reportFileURL == html, "HTML Save establishes the report file and saved revision")
        v.updateReportText(report, id: "saving", html: "<p>New editable finding</p>", refresh: true)
        try await settled(report)
        for format in [ReportFormat.pdf, .docx] {
            let copy = try await write(format, "edited-report-copy")
            precondition(report.reportDirty && report.reportFileURL == html && report.reportSavedRevision == 1, "Export must preserve pending edits and the HTML destination")
            precondition(try Data(contentsOf: html) == original, "Export must not overwrite the HTML file")
            if format == .pdf { precondition(PDFDocument(url: copy)?.string?.contains("New editable finding") == true, "PDF copy includes current edits") }
            v.closeDocument(report)
            try await wait { v.window.attachedSheet != nil }
            precondition(v.documents.contains { $0 === report }, "Closing an exported report must still ask about unsaved HTML edits")
            v.window.endSheet(v.window.attachedSheet!, returnCode: .alertThirdButtonReturn)
            try await wait { v.window.attachedSheet == nil }
        }
        var saved = false
        v.saveReport(report) { saved = true }
        try await wait { saved && !report.fileBusy }
        precondition(!report.reportDirty && report.reportFileURL == html && v.window.attachedSheet == nil, "Save writes to the existing HTML destination without another panel")
        precondition(try String(contentsOf: html, encoding: .utf8).contains("New editable finding"), "HTML Save retains the edits")
        let savedRevision = report.reportSavedRevision
        _ = try await write(.docx, "clean-report-copy")
        precondition(!report.reportDirty && report.reportSavedRevision == savedRevision, "Export does not make a clean report dirty")
        for format in ReportFormat.allCases {
            let before = report.reportSavedRevision
            var finished = false
            v.writeReport(report, to: output.appendingPathComponent("during-save." + format.rawValue), format: format) { finished = true }
            v.updateReportText(report, id: "saving", html: "<p>Edit made during \(format.rawValue) export</p>", refresh: true)
            try await wait { finished && !report.fileBusy }
            precondition(report.reportDirty, "Edits made during \(format.rawValue) export must remain unsaved")
            if format != .html { precondition(report.reportSavedRevision == before, "An export copy cannot advance the saved HTML revision") }
        }
        print("PASS: native Save As defaults, explicit exports, cancellation, new/existing HTML dirty state, close prompts and direct Save"); fflush(stdout)

        // Reliability audit D1: the same file opened again comes forward, and Save does not replace a file changed elsewhere.
        let own = report.reportFileURL!
        let reports = v.documents.filter { $0.kind == "report" }.count
        v.openDocumentURLs([own])
        precondition(v.documents.filter { $0.kind == "report" }.count == reports && v.active === report, "Opening an open report's file again brings that report forward")
        let elsewhere = Data("<!doctype html><p>Saved by another window</p>".utf8)
        try elsewhere.write(to: own)
        v.saveReport(report)
        try await wait { v.window.attachedSheet != nil && !report.fileBusy }
        precondition(try Data(contentsOf: own) == elsewhere && report.reportDirty, "Save must not replace a report file another window or program has changed")
        v.window.endSheet(v.window.attachedSheet!, returnCode: .alertFirstButtonReturn)
        try await wait { v.window.attachedSheet is NSSavePanel }
        (v.window.attachedSheet as! NSSavePanel).cancel(nil)
        try await wait { v.window.attachedSheet == nil }
        precondition(try Data(contentsOf: own) == elsewhere && report.reportDirty, "Cancelling Save As after a conflict keeps both versions")
        print("PASS: reliability audit D1: an open report's file opened again brings that report forward, and Save offers Save As rather than replace a file another window or program changed"); fflush(stdout)

        // Codex's retest of D1: a file that cannot be read is not replaced, one deleted meanwhile is written again, and a save waits
        // while another copy of StatsDirect saves in the same folder, then finds what that copy wrote.
        func sheetText() -> String {
            func texts(_ view: NSView) -> [String] { ((view as? NSTextField).map { [$0.stringValue] } ?? []) + view.subviews.flatMap(texts) }
            return v.window.attachedSheet.flatMap { $0.contentView.map(texts) }?.joined(separator: " ") ?? ""
        }
        // Pull request 77's second review: a name that was free when Save As accepted it is only ever added. A file saved there
        // while the report is captured is kept, the copy is refused, and the report keeps its state.
        for format in [ReportFormat.html, .pdf, .docx] {
            let url = output.appendingPathComponent("appeared-during-capture." + format.rawValue), theirs = Data("Saved by another program".utf8)
            try? FileManager.default.removeItem(at: url)   // free as the name is accepted, whatever an earlier run left in the folder
            var copied = false
            v.writeReport(report, to: url, format: format) { copied = true }
            try theirs.write(to: url)
            try await wait { !report.fileBusy && v.window.attachedSheet != nil }
            let refusal = sheetText(), kept = try Data(contentsOf: url)
            v.window.endSheet(v.window.attachedSheet!); try await wait { v.window.attachedSheet == nil }
            precondition(!copied && kept == theirs && refusal.contains("appeared while it was being saved"),
                         "A \(format.rawValue) copy never replaces a file saved at its new name while the report is captured: \(refusal)")
        }
        print("PASS: pull request 77 second review: a report copy (HTML, PDF or Word) to a name that was free never replaces a file saved there while the report is captured"); fflush(stdout)
        // Windows 5.4.8's Save As rule: a file the user agreed to replace is replaced only while it is the version that was there as
        // its name was accepted. One changed by another program while the report is captured is kept, and the copy is refused.
        for format in [ReportFormat.html, .pdf, .docx] {
            let url = output.appendingPathComponent("changed-during-capture." + format.rawValue), theirs = Data("Changed by another program".utf8)
            try Data("The copy the user agreed to replace".utf8).write(to: url)
            var copied = false
            v.writeReport(report, to: url, format: format) { copied = true }
            try theirs.write(to: url)
            try await wait { !report.fileBusy && v.window.attachedSheet != nil }
            let refusal = sheetText(), kept = try Data(contentsOf: url)
            v.window.endSheet(v.window.attachedSheet!); try await wait { v.window.attachedSheet == nil }
            precondition(!copied && kept == theirs && refusal.contains("because that file changed while it was being saved. The changed file is kept."),
                         "A \(format.rawValue) copy never replaces a file changed while the report is captured: \(refusal)")
        }
        print("PASS: Windows 5.4.8 Save As rule: a report copy (HTML, PDF or Word) never replaces a file another program changed while the report was captured"); fflush(stdout)
        v.writeReport(report, to: own, format: .html)
        try await wait { !report.fileBusy }
        precondition(!report.reportDirty && v.reportFileState(report, at: own) == .unchanged, "Saving over the file records the version written")
        let unreadable = Data("<!doctype html><p>Changed, then made unreadable</p>".utf8)
        try unreadable.write(to: own)
        try FileManager.default.setAttributes([.posixPermissions: 0o200], ofItemAtPath: own.path)
        report.reportRevision += 1
        v.saveReport(report)
        try await wait { v.window.attachedSheet != nil && !report.fileBusy }
        let unreadableText = sheetText()
        v.window.endSheet(v.window.attachedSheet!, returnCode: .alertSecondButtonReturn)
        try await wait { v.window.attachedSheet == nil }
        try FileManager.default.setAttributes([.posixPermissions: 0o644], ofItemAtPath: own.path)
        let afterUnreadable = try Data(contentsOf: own)
        precondition(unreadableText.contains("could not be read") && afterUnreadable == unreadable && report.reportDirty,
                     "A file that cannot be read is not replaced, and the report keeps its changes: \(unreadableText)")
        try FileManager.default.removeItem(at: own)
        v.saveReport(report)
        try await wait { FileManager.default.fileExists(atPath: own.path) && !report.fileBusy }
        let rewritten = String(decoding: try Data(contentsOf: own), as: UTF8.self)
        precondition(!report.reportDirty && v.window.attachedSheet == nil && Viewer.savedReport(in: rewritten) != nil, "A file deleted meanwhile is written again")
        report.reportRevision += 1
        let marker = output.appendingPathComponent("d1-folder-locked"), otherCopy = "<!doctype html><p>Saved by another copy of StatsDirect</p>"
        try? FileManager.default.removeItem(at: marker)
        let holder = Process()
        holder.executableURL = URL(fileURLWithPath: "/usr/bin/python3")
        holder.arguments = ["-I", "-c", "import fcntl,os,sys,time\nd=os.open(os.path.dirname(sys.argv[1]),os.O_RDONLY)\nfcntl.flock(d,fcntl.LOCK_EX)\nopen(sys.argv[2],'w').close()\ntime.sleep(1.5)\nopen(sys.argv[1],'w').write(sys.argv[3])\nos.close(d)",
                            own.path, marker.path, otherCopy]
        try holder.run()
        try await wait { FileManager.default.fileExists(atPath: marker.path) }
        v.saveReport(report)
        try await Task.sleep(nanoseconds: 700_000_000)
        let waited = report.fileBusy && v.window.attachedSheet == nil
        try await wait { v.window.attachedSheet != nil && !report.fileBusy }
        let lockedText = sheetText()
        v.window.endSheet(v.window.attachedSheet!, returnCode: .alertSecondButtonReturn)
        try await wait { v.window.attachedSheet == nil }
        holder.waitUntilExit()
        let afterLock = String(decoding: try Data(contentsOf: own), as: UTF8.self)
        precondition(waited && holder.terminationStatus == 0 && lockedText.contains("was changed by another") && afterLock == otherCopy && report.reportDirty,
                     "A save waits for another copy of StatsDirect saving in the folder and keeps both versions: waited \(waited), \(lockedText)")
        // Codex's second retest: a folder that may be written but not listed (mode 0300) is locked too, and one that cannot be locked
        // at all is not written: the file is unchanged and the report keeps its changes for Save As.
        let folder = own.deletingLastPathComponent(), folderMode = try FileManager.default.attributesOfItem(atPath: folder.path)[.posixPermissions] as! NSNumber
        let unlisted = "<!doctype html><p>Saved by another copy of StatsDirect in a folder that cannot be listed</p>"
        try? FileManager.default.removeItem(at: marker)
        let searchHolder = Process()
        searchHolder.executableURL = URL(fileURLWithPath: "/usr/bin/python3")
        searchHolder.arguments = ["-I", "-c", "import fcntl,os,sys,time\nd=os.open(os.path.dirname(sys.argv[1]),getattr(os,'O_SEARCH',0x40100000))\nfcntl.flock(d,fcntl.LOCK_EX)\nopen(sys.argv[2],'w').close()\ntime.sleep(1.5)\nopen(sys.argv[1],'w').write(sys.argv[3])\nos.close(d)",
                                  own.path, marker.path, unlisted]
        try FileManager.default.setAttributes([.posixPermissions: 0o300], ofItemAtPath: folder.path)
        try searchHolder.run()
        try await wait { FileManager.default.fileExists(atPath: marker.path) }
        report.reportRevision += 1
        v.saveReport(report)
        try await Task.sleep(nanoseconds: 700_000_000)
        let waitedUnlisted = report.fileBusy && v.window.attachedSheet == nil
        try await wait { v.window.attachedSheet != nil && !report.fileBusy }
        let unlistedText = sheetText()
        v.window.endSheet(v.window.attachedSheet!, returnCode: .alertSecondButtonReturn)
        try await wait { v.window.attachedSheet == nil }
        searchHolder.waitUntilExit()
        try FileManager.default.setAttributes([.posixPermissions: folderMode], ofItemAtPath: folder.path)
        let afterUnlisted = String(decoding: try Data(contentsOf: own), as: UTF8.self)
        precondition(waitedUnlisted && searchHolder.terminationStatus == 0 && unlistedText.contains("was changed by another") && afterUnlisted == unlisted && report.reportDirty,
                     "A folder that cannot be listed is locked too: waited \(waitedUnlisted), \(unlistedText)")
        FolderLock.unavailableForTesting = true
        report.reportRevision += 1
        v.saveReport(report)
        try await wait { v.window.attachedSheet != nil && !report.fileBusy }
        let unlockableText = sheetText()
        v.window.endSheet(v.window.attachedSheet!, returnCode: .alertSecondButtonReturn)
        try await wait { v.window.attachedSheet == nil }
        FolderLock.unavailableForTesting = false
        let unlockableFile = String(decoding: try Data(contentsOf: own), as: UTF8.self)
        precondition(unlockableText.contains("cannot check that no other window") && unlockableFile == unlisted && report.reportDirty,
                     "A folder that cannot be locked is not written: \(unlockableText)")
        print("PASS: reliability audit D1 (Codex's retest): a report file that cannot be read is not replaced, one deleted meanwhile is written again, and a save waits while another copy of StatsDirect holds the folder, then offers Save As")
        print("PASS: reliability audit D1 (Codex's second retest): a folder that may be written but not listed is locked as well, and a report is not saved over its file in a folder that cannot be locked: the file is unchanged and the report keeps its changes for Save As"); fflush(stdout)

        // Reliability audit D2: no HTML file is written that would reopen without its results. Codex's retest: a report at the limit
        // is saved and opened again for real (the WebKit conversion, each result's run record and the page), in good time, not only
        // read back by the block reader.
        func d2Record(_ i: Int) -> String {
            "{\"schema\":\"statsdirect.run-record\",\"version\":1,\"operation\":\"TPaired\",\"title\":\"Result \(i)\",\"run\":\"2026-12-19T14:00:00Z\",\"parameters\":[]}"
        }
        // With a table, a result takes about 8 kB of the saved page (its presentation is written out on every element), so 10,000 of
        // them pass the 30 MB HTML limit, which refuses them before anything is written; 10,000 one-line results fit.
        func d2Results(_ count: Int, tables: Bool) -> [ReportEntry] {
            (0..<count).map { ReportEntry(id: "d2-\($0)", title: "Result \($0)", operation: "TPaired",
                                          body: tables ? "<p>Result \($0)</p><table><tr><th>Statistic</th><th>Value</th></tr><tr><td>t</td><td>1.\($0)</td></tr></table>" : "<p>t = 1.\($0)</p>",
                                          record: d2Record($0)) }
        }
        func d2Ready(_ doc: Document, within seconds: Double, _ what: String) async throws {
            let deadline = Date().addingTimeInterval(seconds)
            while true {
                if !doc.web.isLoading, (try? await doc.web.evaluateJavaScript("document.readyState==='complete'&&!!window.StatsDirectReportEditor")) as? Bool == true { break }
                precondition(Date() < deadline, "\(what) was ready within \(Int(seconds)) seconds (\(doc.reportEntries?.count ?? 0) results)")
                try await Task.sleep(nanoseconds: 100_000_000)
            }
            try await Task.sleep(nanoseconds: 100_000_000)
        }
        func d2Seconds(_ since: Date) -> String { String(format: "%.1f", Date().timeIntervalSince(since)) }
        var limitPage = ""
        for (count, tables) in [(1_001, true), (10_000, false)] {
            let large = v.makeReport()
            defer { if v.documents.contains(where: { $0 === large }) { v.remove(large) } }
            large.reportEntries = d2Results(count, tables: tables); large.reportRevision = 1
            var clock = Date()
            v.renderReport(large); try await d2Ready(large, within: 180, "A report of \(count) results")
            let shown = d2Seconds(clock)
            clock = Date()
            let page = String(decoding: try await v.reportExportData(large, format: .html), as: UTF8.self)
            let saved = d2Seconds(clock)
            precondition(Viewer.savedReport(in: page)?.entries.count == count, "A report of \(count) results saves its results block whole")
            if count == 10_000 {
                limitPage = page
                // One result more is refused before anything is written.
                var refused = ""
                do { _ = try await v.reportExportData(large, format: .html, entries: d2Results(10_001, tables: false)) } catch { refused = error.localizedDescription }
                precondition(refused == "This report has 10,001 sections, more than the 10,000 StatsDirect can open again, so it was not saved. Delete sections, then save it again.", "A report of 10,001 results is refused as HTML, with Windows' sentence: \(refused)")
            }
            v.remove(large)
            let file = output.appendingPathComponent("d2-\(count)-results.html")
            try Data(page.utf8).write(to: file)
            print("D2 timing: \(count) results\(tables ? " with tables" : "") (\(page.utf8.count / 1_000) kB): shown \(shown) s, saved \(saved) s"); fflush(stdout)
            clock = Date()
            let reopened = try await v.importReport(file)
            defer { if v.documents.contains(where: { $0 === reopened }) { v.remove(reopened) } }
            let opened = d2Seconds(clock)
            clock = Date()
            try await d2Ready(reopened, within: 180, "The reopened report of \(count) results")
            let reshown = d2Seconds(clock)
            let entries = reopened.reportEntries ?? []
            let blocks = try await reopened.web.evaluateJavaScript("document.querySelectorAll('article.report-entry').length") as? Int
            precondition(entries.count == count && blocks == count, "A saved report of \(count) results reopens whole: \(entries.count) results, \(blocks ?? -1) on the page")
            let astray = entries.enumerated().first { i, entry in
                !(entry.title == "Result \(i)" && entry.operation == "TPaired" && entry.record == d2Record(i) && entry.body.contains(tables ? "1.\(i)</td>" : "t = 1.\(i)<"))
            }
            precondition(astray == nil, "Every reopened result keeps its title, operation, run record and content, in order; result \(astray?.offset ?? -1) has " +
                         "\(astray?.element.title ?? ""), \(astray?.element.operation ?? ""), record \(astray?.element.record?.prefix(120) ?? "none"), \(astray?.element.body.prefix(160) ?? "")")
            if count == 10_000 {
                // Windows' rule (5.4.7, 4f303b25): a full report refuses a further result, as an analysis, R or the tutor gives it, and Add
                // Text, before anything changes, so it is not marked changed, and the status line says why. One section fewer takes a result.
                reopened.reportSavedRevision = reopened.reportRevision
                let revision = reopened.reportRevision, reports = v.documents.filter({ $0.reportEntries != nil }).count
                func one(_ id: String) -> ReportEntry { ReportEntry(id: id, title: "One more", operation: "TPaired", body: "<p>t = 2.5</p>", record: nil) }
                var refusals: [String] = []
                do { _ = try v.addResult(one("d2-into-full"), to: reopened) } catch { refusals.append(error.localizedDescription) }
                v.activeReportID = reopened.id
                do { _ = try v.addResult(one("d2-into-current")) } catch { refusals.append(error.localizedDescription) }
                v.editReport(reopened, ["action": "addText"])
                let afterRefusals = (reopened.reportEntries?.count ?? 0, reopened.reportRevision, reopened.reportDirty, v.status.stringValue)
                precondition(refusals.count == 2 && refusals.allSatisfy { $0 == ReportFull.message } && afterRefusals.0 == 10_000 && afterRefusals.1 == revision
                             && !afterRefusals.2 && afterRefusals.3 == ReportFull.message && v.documents.filter({ $0.reportEntries != nil }).count == reports,
                             "A full report refuses a further result and Add Text, unchanged and not marked changed, and says why: \(refusals), \(afterRefusals)")
                reopened.reportEntries?.removeLast()
                let accepted = try v.addResult(one("d2-into-room"), to: reopened)
                precondition(accepted === reopened && reopened.reportEntries?.count == 10_000 && reopened.reportEntries?.last?.id == "d2-into-room" && reopened.reportRevision > revision,
                             "A report with room for one more section takes a result")
                // Codex's retest of Windows dc510bdd (Windows 6b0f75f7): Undo after a deletion and new results would make more than 10,000.
                // It is refused before anything changes, and the step stays next; an Undo that fits works as before.
                let all = reopened.reportEntries ?? []
                let gone = [all[5].id, all[6].id]
                v.editReport(reopened, ["action": "editBodies", "edits": [[String: String]](), "remove": gone])
                precondition(reopened.reportEntries?.count == 9_998 && reopened.reportUndo.last?.removed.map(\.entry.id) == gone, "The page deletes two sections as one step")
                for id in ["d2-after-delete-1", "d2-after-delete-2"] { _ = try v.addResult(one(id), to: reopened) }
                struct Held: Equatable { let count: Int, revision: Int, dirty: Bool, undo: Int, redo: Int, undoRemoved: [String], redoAdded: [String] }
                func held() -> Held {
                    Held(count: reopened.reportEntries?.count ?? 0, revision: reopened.reportRevision, dirty: reopened.reportDirty, undo: reopened.reportUndo.count,
                         redo: reopened.reportRedo.count, undoRemoved: reopened.reportUndo.last?.removed.map(\.entry.id) ?? [],
                         redoAdded: reopened.reportRedo.last?.added.map(\.entry.id) ?? [])
                }
                reopened.reportSavedRevision = reopened.reportRevision
                var before = held()
                v.editReport(reopened, ["action": "undoText"])
                precondition(held() == before && before.count == 10_000 && !before.dirty && before.undoRemoved == gone && v.status.stringValue ==
                             "Nothing was undone: bringing back 2 deleted sections would take this report to 10,002 sections, more than the 10,000 StatsDirect can save and open again.",
                             "Undo that would bring back two deleted sections into a full report changes nothing, and says why: \(held()), \(v.status.stringValue)")
                precondition(ReportFull.stepRefused(undo: true, sections: 1, after: 10_001) ==
                             "Nothing was undone: bringing back the deleted section would take this report to 10,001 sections, more than the 10,000 StatsDirect can save and open again.",
                             "One deleted section is named as Windows names it")
                reopened.reportEntries?.removeAll { $0.id == "d2-after-delete-2" }
                before = held()
                v.editReport(reopened, ["action": "undoText"])
                precondition(held() == before && v.status.stringValue.contains("bringing back 2 deleted sections would take this report to 10,001 sections"),
                             "With room for one of two deleted sections, Undo still changes nothing: \(held()), \(v.status.stringValue)")
                reopened.reportEntries?.removeAll { $0.id == "d2-after-delete-1" }
                v.editReport(reopened, ["action": "undoText"])
                precondition(reopened.reportEntries?.count == 10_000 && reopened.reportEntries?[5].id == gone[0] && reopened.reportEntries?[6].id == gone[1]
                             && reopened.reportRedo.last?.removed.map(\.entry.id) == gone, "With room, Undo brings the deleted sections back in their places")
                // On the Mac a Redo can bring a text section back after results were added; it is refused the same way.
                reopened.reportEntries?.removeLast()
                v.editReport(reopened, ["action": "addText"])
                let text = reopened.reportEntries?.last?.id ?? ""
                v.editReport(reopened, ["action": "undoText"])
                _ = try v.addResult(one("d2-after-undo"), to: reopened)
                reopened.reportSavedRevision = reopened.reportRevision
                before = held()
                v.editReport(reopened, ["action": "redoText"])
                precondition(held() == before && before.count == 10_000 && !before.dirty && before.redoAdded == [text] && v.status.stringValue ==
                             "Nothing was redone: adding the text section again would take this report to 10,001 sections, more than the 10,000 StatsDirect can save and open again.",
                             "Redo that would add a text section to a full report changes nothing, and says why: \(held()), \(v.status.stringValue)")
                reopened.reportEntries?.removeAll { $0.id == "d2-after-undo" }
                v.editReport(reopened, ["action": "redoText"])
                precondition(reopened.reportEntries?.count == 10_000 && reopened.reportEntries?.last?.id == text, "With room, Redo brings the text section back")
                // As a defence, a notebook of more than 10,000 sections is never written (an HTML file is checked above). Add Text drew the
                // page again, so wait for it first.
                try await d2Ready(reopened, within: 180, "The report after Add Text, Undo and Redo")
                reopened.reportEntries?.append(one("d2-over"))
                var notebookRefusal = ""
                do { _ = try await v.notebookExportData(reopened) } catch { notebookRefusal = error.localizedDescription }
                precondition(notebookRefusal == ReportFull.notSaved(10_001) && notebookRefusal.hasPrefix("This report has 10,001 sections"),
                             "A notebook of 10,001 sections is not written: \(notebookRefusal)")
                reopened.reportEntries?.removeLast()
                print("PASS: reliability audit D2 (Codex's retest of Windows dc510bdd; Windows 6b0f75f7): at 10,000 sections, an Undo that would bring back deleted sections, and a Redo that would add a text section again, change nothing (sections, revision, unsaved state and both histories) and say why with Windows' sentence; with room, each works as before; a notebook of 10,001 sections is not written"); fflush(stdout)
                print("PASS: reliability audit D2 (Windows 4f303b25): a report holding 10,000 sections refuses a further result, whether named or the current report, and Add Text, without being marked changed and saying why in the status line; with room for one more it takes a result"); fflush(stdout)
            }
            v.remove(reopened)
            print("D2 timing: \(count) results reopened in \(opened) s and shown again in \(reshown) s, every result with its title, content and run record"); fflush(stdout)
        }
        func opening(_ page: String, _ name: String) async throws -> String {
            let file = output.appendingPathComponent(name)
            try Data(page.utf8).write(to: file)
            let before = v.documents.count
            do { _ = try await v.importReport(file) } catch { precondition(v.documents.count == before, "A refused report opens no tab"); return error.localizedDescription }
            return ""
        }
        precondition(limitPage.components(separatedBy: "\"entries\":[").count == 2, "The results block has one entry list")
        let over = limitPage.replacingOccurrences(of: "\"entries\":[", with: "\"entries\":[{\"id\":\"extra\",\"title\":\"Extra\",\"operation\":\"\",\"html\":\"\"},")
        let overMessage = try await opening(over, "over-limit.html")
        precondition(overMessage.contains("This report has 10,001 sections, more than the 10,000 StatsDirect can open. The file is unchanged"), "A file of 10,001 results is refused with the reason: \(overMessage)")
        // The block's own version is its first or last member; each run record inside it has a version of its own.
        let blockStart = "id=\"statsdirect-report-data\">"
        guard let open = limitPage.range(of: blockStart), let close = limitPage.range(of: "</script>", range: open.upperBound..<limitPage.endIndex) else { preconditionFailure("The saved page has its results block") }
        let block = String(limitPage[open.upperBound..<close.lowerBound])
        let newer: String
        if block.hasPrefix("{\"version\":1,") { newer = "{\"version\":2," + block.dropFirst("{\"version\":1,".count) }
        else { precondition(block.hasSuffix(",\"version\":1}"), "The results block states its version first or last"); newer = block.dropLast(",\"version\":1}".count) + ",\"version\":2}" }
        let damagedMessage = try await opening(limitPage.replacingCharacters(in: open.upperBound..<close.lowerBound, with: newer), "newer-block.html")
        precondition(damagedMessage.contains("damaged or from a newer version"), "A results block that cannot be read is refused: \(damagedMessage)")
        print("PASS: reliability audit D2: reports of 1,001 results with tables and 10,000 one-line results, each with its run record, are saved as HTML and reopened whole by the real conversion, each result with its title, content and run record; 10,001 are not saved as HTML, and a file whose results block holds 10,001 results or cannot be read is refused with its reason rather than opened as one plain result")

        // Reliability audit D3: the stored results are those of the page written.
        let pair = v.makeReport()
        defer { if v.documents.contains(where: { $0 === pair }) { v.remove(pair) } }
        pair.reportEntries = ["d3-a", "d3-b"].map { ReportEntry(id: $0, title: $0, operation: "", body: "<p>\($0)</p>", record: nil) }
        pair.reportRevision = 1
        v.renderReport(pair); try await settled(pair)
        let frozen = pair.reportEntries!
        guard let captured = try await v.reportScript(pair, method: "capture") else { precondition(false, "The report page was not captured"); return }
        // The second result is removed after the page was captured, as when it is removed while a save waits.
        pair.reportEntries = [frozen[0]]; pair.reportRevision += 1
        let stored = try await v.reportMetadata(pair, in: captured, entries: frozen)
        precondition(Viewer.savedReport(in: stored)?.entries.map(\.id) == ["d3-a", "d3-b"], "The stored results are the page's, as Save was chosen")
        // Here the removal reaches the page before it is captured: the page's results differ from those taken as Save was chosen.
        v.renderReport(pair); try await settled(pair)
        guard let later = try await v.reportScript(pair, method: "capture") else { precondition(false, "The report page was not captured"); return }
        var mismatch = ""
        do { _ = try await v.reportMetadata(pair, in: later, entries: frozen) } catch { mismatch = error.localizedDescription }
        precondition(mismatch.contains("changed while it was being saved"), "A page whose results differ from the stored ones is not written: \(mismatch)")
        // Codex's retest: only the blank text block an empty report keeps for the caret is no result; one holding words, a picture,
        // or any other block is a change.
        func emptyReportPage(_ id: String, _ body: String) async -> String {
            do { _ = try await v.reportMetadata(pair, in: "<!doctype html><main id='report-results'><article class='report-entry' id='\(id)'><div class='report-body'>\(body)</div></article></main>", entries: []); return "" }
            catch { return error.localizedDescription }
        }
        let caret = "result-text-" + pair.id
        let blank = await emptyReportPage(caret, "<p><br></p>"), words = await emptyReportPage(caret, "<p>user words</p>")
        let picture = await emptyReportPage(caret, "<p><img src='data:,'></p>"), other = await emptyReportPage("result-text-other", "<p><br></p>")
        precondition(blank.isEmpty && [words, picture, other].allSatisfy { $0.contains("changed while it was being saved") },
                     "Only the blank caret block of an empty report is left out: \([blank, words, picture, other])")
        print("PASS: reliability audit D3: a saved report stores the results of the page it writes, those of the moment Save was chosen, and a page whose results differ is not written"); fflush(stdout)
    }
}
