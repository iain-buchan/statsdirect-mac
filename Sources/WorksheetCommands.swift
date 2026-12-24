import Cocoa
import WebKit

// The same command and validation path serves the menu bar, the grid context
// menu and VoiceOver. Only the context menu carries an existing selection token.
extension Viewer {
    func addSheetCommands(to menu: NSMenu, document: Document? = nil, token: String? = nil) {
        func item(_ title: String, _ action: String, in target: NSMenu) {
            let entry = NSMenuItem(title: title, action: #selector(runSheetCommand(_:)), keyEquivalent: "")
            entry.target = self
            var context = ["command": action]
            if let token, let document {
                context["token"] = token
                context["document"] = document.id
                entry.isEnabled = sheetCommandEnabled(action, document)
            }
            entry.representedObject = context
            target.addItem(entry)
        }
        func group(_ title: String, _ actions: [(String,String)]) {
            let entry = NSMenuItem(title: title, action: nil, keyEquivalent: "")
            let child = NSMenu(title: title)
            child.autoenablesItems = token == nil
            for (name,action) in actions { item(name, action, in: child) }
            entry.submenu = child
            menu.addItem(entry)
        }
        group("Row", [("Hide","hideRows"), ("Unhide","unhideRows")])
        group("Column", [("Hide","hideColumns"), ("Unhide","unhideColumns")])
    }

    func sheetCommandEnabled(_ action: String, _ doc: Document) -> Bool {
        guard active === doc, doc.kind == "grid", !doc.gridUnavailable, !doc.fileBusy,
              !doc.web.isLoading, window.attachedSheet == nil, NSApp.modalWindow == nil,
              activeGraphEditor == nil else { return false }
        let state = doc.worksheetMenuState
        func flag(_ key: String) -> Bool { state[key] as? Bool == true }
        guard !flag("locked") else { return false }
        switch action {
        case "unhideRows": return flag("hiddenRows")
        case "unhideColumns": return flag("hiddenColumns")
        case "hideRows": return flag("hasSelection") && !flag("hasColumns")
        case "hideColumns": return flag("hasSelection") && !flag("hasRows")
        default: return false
        }
    }

    @objc func runSheetCommand(_ item: NSMenuItem) {
        guard let doc = active, let request = item.representedObject as? [String:String],
              let action = request["command"], sheetCommandEnabled(action, doc),
              request["document"] == nil || request["document"] == doc.id else { return }
        callSheetCommand(doc, action, token: request["token"])
    }

    func callSheetCommand(_ doc: Document, _ command: String, options: [String:Any] = [:],
                          token: String? = nil, then: (([String:Any]) -> Void)? = nil) {
        guard active === doc, !doc.gridUnavailable, !doc.fileBusy else { return }
        let arguments: [String: Any] = ["command":command, "options":options, "token":token ?? ""]
        doc.web.callAsyncJavaScript("return window.statsDirectGrid.worksheetCommand(command, options, token || undefined)",
                                    arguments:arguments, in:nil, in:.page) { outcome in
            guard self.active === doc, !doc.gridUnavailable else { return }
            switch outcome {
            case .failure(let error): self.gridStatus(doc, self.javaScriptMessage(error))
            case .success(let result):
                guard let info = result as? [String:Any], info["ok"] as? Bool == true else {
                    self.status.stringValue = (result as? [String:Any])?["message"] as? String ?? "The worksheet command could not be completed."
                    return
                }
                then?(info)
            }
        }
    }
}
