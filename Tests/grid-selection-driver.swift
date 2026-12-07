import Cocoa
import WebKit

@main struct GridSelectionTests {
    @MainActor static func main() {
        let app=NSApplication.shared; app.setActivationPolicy(.regular)
        let root=URL(fileURLWithPath:CommandLine.arguments[1],isDirectory:true)
        let window=NSWindow(contentRect:NSRect(x:0,y:0,width:1000,height:650),styleMask:[.titled,.closable,.resizable],backing:.buffered,defer:false)
        window.title="StatsDirect column selection checks"
        let web=WKWebView(); window.contentView=web
        web.loadFileURL(root.appendingPathComponent("Content/Grid/index.html"),allowingReadAccessTo:root.appendingPathComponent("Content"))
        // Synthetic events still need the same focused, laid-out worksheet as
        // a user's gesture. An inactive window can have a canvas before Glide's
        // visible-region and input effects have settled.
        window.center(); window.makeKeyAndOrderFront(nil); app.activate(ignoringOtherApps:true)
        window.contentView?.layoutSubtreeIfNeeded(); window.makeFirstResponder(web)
        let watchdog=DispatchWorkItem { print("FAIL: column selection checks timed out"); fflush(stdout); exit(1) }
        DispatchQueue.global().asyncAfter(deadline:.now()+60,execute:watchdog)
        Task { @MainActor in
            do {
                var ready=false
                for _ in 0..<100 {
                    if window.isKeyWindow, app.isActive, (try? await web.evaluateJavaScript("document.hasFocus() && document.visibilityState==='visible' && !!window.statsDirectGrid && !!document.querySelector('.dvn-scroller') && document.querySelector('canvas')?.getBoundingClientRect().width > 0")) as? Bool==true { ready=true; break }
                    try await Task.sleep(nanoseconds:100_000_000)
                }
                guard ready else {throw NSError(domain:"GridSelectionTests",code:1,userInfo:[NSLocalizedDescriptionKey:"Grid did not acquire native/browser focus and a rendered canvas before the gesture"])}
                let script=try String(contentsOf:root.appendingPathComponent("Tests/grid-selection-ui.js"),encoding:.utf8)
                guard let result = try await web.callAsyncJavaScript(script, arguments: [:], in: nil, contentWorld: .page) as? [String: Any],
                      let checks = result["checks"] as? String, let coordinates = result["point"] as? [Double], coordinates.count == 2 else {
                    throw NSError(domain: "GridSelectionTests", code: 2, userInfo: [NSLocalizedDescriptionKey: "Grid gesture results are missing the native test point"])
                }
                print(checks); fflush(stdout)
                let x = coordinates[0], y = coordinates[1]
                let location = web.convert(NSPoint(x: x, y: web.isFlipped ? y : web.bounds.height - y), to: nil)
                for type: NSEvent.EventType in [.mouseMoved, .leftMouseDown, .leftMouseUp] {
                    guard let event = NSEvent.mouseEvent(with: type, location: location, modifierFlags: .shift,
                                                        timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber,
                                                        context: nil, eventNumber: 0, clickCount: 1, pressure: type == .leftMouseDown ? 1 : 0) else {
                        throw NSError(domain: "GridSelectionTests", code: 3, userInfo: [NSLocalizedDescriptionKey: "AppKit could not create the Shift-click"])
                    }
                    window.sendEvent(event)
                }
                let probe = """
                (() => {
                  const slices = statsDirectGrid.analysisSource().slices?.map(({column,firstRow,lastRow}) => [column,firstRow,lastRow]);
                  return window.trustedShiftClick && JSON.stringify(slices) === '[[0,2,4],[1,6,10]]';
                })()
                """
                var preserved = false
                for _ in 0..<50 {
                    if try await web.evaluateJavaScript(probe) as? Bool == true { preserved = true; break }
                    try await Task.sleep(for: .milliseconds(100))
                }
                guard preserved else {
                    let state = try await web.evaluateJavaScript("JSON.stringify({trusted:window.trustedShiftClick, source:statsDirectGrid.analysisSource()})")
                    throw NSError(domain: "GridSelectionTests", code: 4, userInfo: [NSLocalizedDescriptionKey: "Native Shift-click did not extend just the active rectangle: \(String(describing: state))"])
                }
                print("PASS: trusted AppKit Shift-click extends the active rectangle and retains earlier ranges"); fflush(stdout)
                let editing = try String(contentsOf: root.appendingPathComponent("Tests/worksheet-edit-ui.js"), encoding: .utf8)
                let editChecks = try await web.callAsyncJavaScript(editing, arguments: [:], in: nil, contentWorld: .page)
                guard let editChecks = editChecks as? String else {
                    throw NSError(domain: "GridSelectionTests", code: 5, userInfo: [NSLocalizedDescriptionKey: "No editing results from the worksheet"])
                }
                print(editChecks); fflush(stdout)
                watchdog.cancel()
                if !CommandLine.arguments.contains("--stay-open") { app.terminate(nil) }
            } catch { print("FAIL: \(error); keyWindow=\(window.isKeyWindow); appActive=\(app.isActive); frontmost=\(NSWorkspace.shared.frontmostApplication?.bundleIdentifier ?? "unknown")"); fflush(stdout); exit(1) }
        }
        app.run()
    }
}
