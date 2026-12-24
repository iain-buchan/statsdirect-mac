import Cocoa
import PDFKit
import WebKit

/// The typing cursor stays on the screen. WebKit draws it on paper too, over a letter or beside a value of a table.
extension ReportExportTests {
    @MainActor static func printsNoCaret(_ v: Viewer) async throws {
        let doc = try await oneResult(v, "<p>One line of a report</p>")
        for _ in 0..<50 where !(NSApp.isActive && v.window.isKeyWindow) {
            NSApp.activate(ignoringOtherApps: true); v.window.makeKeyAndOrderFront(nil)
            try await Task.sleep(nanoseconds: 100_000_000)
        }
        v.window.makeFirstResponder(doc.web)
        /// The first printed page without its margins, which hold the time.
        func paper() async throws -> [UInt8] {
            let file = FileManager.default.temporaryDirectory.appendingPathComponent("report-\(UUID().uuidString).pdf")
            defer { try? FileManager.default.removeItem(at: file) }
            let operation = doc.web.pagePrintOperation(title: "Report"), info = operation.printInfo
            info.jobDisposition = .save; info.dictionary()[NSPrintInfo.AttributeKey.jobSavingURL] = file
            operation.printInfo = info; operation.showsPrintPanel = false; operation.showsProgressPanel = false
            operation.view?.frame = NSRect(origin: .zero, size: info.imageablePageBounds.size)
            operation.runModal(for: v.window, delegate: nil, didRun: nil, contextInfo: nil)
            var page: PDFPage?
            for _ in 0..<200 where page == nil {
                try await Task.sleep(nanoseconds: 50_000_000)
                page = PDFDocument(url: file)?.page(at: 0)
            }
            guard let page else { preconditionFailure("the report was not printed") }
            let box = page.bounds(for: .mediaBox), width = Int(box.width) * 2, height = (Int(box.height) - 104) * 2
            var points = [UInt8](repeating: 255, count: width * height)
            points.withUnsafeMutableBytes { bytes in
                guard let context = CGContext(data: bytes.baseAddress, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width,
                                              space: CGColorSpaceCreateDeviceGray(), bitmapInfo: 0) else { return }
                context.setFillColor(gray: 1, alpha: 1); context.fill(CGRect(x: 0, y: 0, width: width, height: height))
                context.scaleBy(x: 2, y: 2); context.translateBy(x: 0, y: -54)
                page.draw(with: .mediaBox, to: context)
            }
            return points
        }
        _ = try await doc.web.evaluateJavaScript("getSelection().removeAllRanges()")
        let without = try await paper()
        precondition(without.contains { $0 < 128 }, "the printed report has its text")
        _ = try await doc.web.evaluateJavaScript("(()=>{document.getElementById('report-results').focus();getSelection().collapse(document.querySelector('#report-results p').firstChild,3)})()")
        // It blinks: at one of these moments at least it is there.
        for wait in [60, 200, 340, 480] {
            try await Task.sleep(nanoseconds: UInt64(wait) * 1_000_000)
            let with = try await paper(), more = zip(without, with).filter { $0 != $1 }.count
            precondition(more == 0, "the typing cursor is on paper: \(more) points")
        }
        let kept = try await doc.web.evaluateJavaScript("getSelection().type+' '+getSelection().anchorOffset") as? String ?? ""
        precondition(kept == "Caret 3", "printing leaves the caret where it is: \(kept)")
        v.remove(doc)
        print("PASS: a report prints without the typing cursor"); fflush(stdout)
    }
}
