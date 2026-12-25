import Cocoa
import WebKit

extension Viewer {
    func showGridContextMenu(for doc: Document, body: [String: Any]) {
        guard active === doc, !doc.gridUnavailable, doc.web.window === window,
              window.attachedSheet == nil, NSApp.modalWindow == nil,
              let token = body["token"] as? String, UUID(uuidString: token) != nil,
              let editable = body["editable"] as? Bool,
              let x = body["x"] as? Double, x.isFinite,
              let y = body["y"] as? Double, y.isFinite else { return }
        let bounds = doc.web.bounds
        let point = NSPoint(x: bounds.minX + x, y: doc.web.isFlipped ? bounds.minY + y : bounds.maxY - y)
        guard bounds.contains(point) else { return }
        let menu = gridContextMenu(for: doc, token: token, editable: editable, readOnlyCell: body["readOnlyCell"] as? Bool == true)
        menu.popUp(positioning: nil, at: point, in: doc.web)
    }

    func gridContextMenu(for doc: Document, token: String, editable: Bool, readOnlyCell: Bool = false) -> NSMenu {
        let menu = NSMenu(title: "Worksheet")
        menu.autoenablesItems = false
        let canPaste = worksheetPasteboard.availableType(from: [.string]) != nil
        for (title, command) in [("Cut", "cut"), ("Copy", "copy"), ("Paste", "paste"),
                                 ("Clear Contents", "clear"), ("Select All", "selectAll")] {
            if command == "clear" { menu.addItem(.separator()) }
            let item = NSMenuItem(title: title, action: #selector(performGridContextCommand(_:)), keyEquivalent: "")
            item.target = self
            item.representedObject = ["document": doc.id, "token": token, "command": command]
            item.isEnabled = command == "selectAll" || editable && (!readOnlyCell || command == "copy") && (command != "paste" || canPaste)
            menu.addItem(item)
        }
        menu.addItem(.separator())
        addSheetCommands(to: menu, document: doc, token: token)
        return menu
    }

    @objc func performGridContextCommand(_ sender: NSMenuItem) {
        guard sender.isEnabled, let doc = active, doc.kind == "grid", !doc.gridUnavailable, !doc.web.isLoading,
              window.attachedSheet == nil, NSApp.modalWindow == nil,
              let context = sender.representedObject as? [String: String], context["document"] == doc.id,
              let token = context["token"], let command = context["command"], ["cut", "copy", "paste", "clear", "selectAll"].contains(command) else { return }
        var clipboardArgument = ""
        if command == "paste" {
            guard let text = worksheetPasteboard.string(forType: .string) else { return }
            clipboardArgument = ",\(jsString(text))"
        }
        doc.web.evaluateJavaScript("window.statsDirectGrid?.gridContextCommand(\(jsString(token)),\(jsString(command))\(clipboardArgument))")
    }
}
