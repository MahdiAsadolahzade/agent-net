// AgentNet menu bar app. Shows the guard state (read from status.json, world readable) and sends
// pause / resume / restore to /usr/local/bin/agentnet through the administrator prompt.
import Cocoa

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var item: NSStatusItem!
    private let statusLine = NSMenuItem(title: "AgentNet: checking...", action: nil, keyEquivalent: "")
    private let statusPath = "/Library/Application Support/AgentNet/status.json"
    private let logPath = "/Library/Application Support/AgentNet/guard.log"
    private var timer: Timer?

    func applicationDidFinishLaunching(_ notification: Notification) {
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        if let icon = NSImage(systemSymbolName: "shield.lefthalf.filled", accessibilityDescription: "AgentNet") {
            icon.isTemplate = true
            item.button?.image = icon
        } else {
            item.button?.title = "AN"
        }

        let menu = NSMenu()
        statusLine.isEnabled = false
        menu.addItem(statusLine)
        menu.addItem(NSMenuItem.separator())
        menu.addItem(makeItem("Pause for 30 minutes", #selector(pauseThirtyMinutes)))
        menu.addItem(makeItem("Resume protection", #selector(resumeProtection)))
        menu.addItem(makeItem("Restore network now", #selector(restoreNetwork)))
        menu.addItem(makeItem("Open log", #selector(openLog)))
        menu.addItem(NSMenuItem.separator())
        let quit = NSMenuItem(title: "Quit AgentNet", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        menu.addItem(quit)
        item.menu = menu

        refresh()
        timer = Timer.scheduledTimer(withTimeInterval: 5, repeats: true) { [weak self] _ in self?.refresh() }
    }

    private func makeItem(_ title: String, _ action: Selector) -> NSMenuItem {
        let entry = NSMenuItem(title: title, action: action, keyEquivalent: "")
        entry.target = self
        return entry
    }

    @objc func pauseThirtyMinutes() { runAsAdministrator("/usr/local/bin/agentnet pause 30") }
    @objc func resumeProtection() { runAsAdministrator("/usr/local/bin/agentnet resume") }
    @objc func restoreNetwork() { runAsAdministrator("/usr/local/bin/agentnet restore") }

    @objc func openLog() {
        NSWorkspace.shared.open(URL(fileURLWithPath: logPath))
    }

    private func runAsAdministrator(_ command: String) {
        let escaped = command.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"")
        let source = "do shell script \"\(escaped)\" with administrator privileges"
        var error: NSDictionary?
        if let script = NSAppleScript(source: source) {
            script.executeAndReturnError(&error)
        }
        if let error = error {
            NSLog("AgentNet command failed: %@", error)
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + 1) { self.refresh() }
    }

    private func refresh() {
        guard let data = try? Data(contentsOf: URL(fileURLWithPath: statusPath)),
              let object = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else {
            statusLine.title = "AgentNet: guard not running"
            item.button?.toolTip = "AgentNet: guard not running"
            return
        }
        let paused = object["paused"] as? Bool ?? false
        let tunnel = object["tunnelRunning"] as? Bool ?? false
        let leaks = object["leaks"] as? [String] ?? []
        var text: String
        if paused {
            text = "AgentNet: paused"
        } else if tunnel {
            text = "AgentNet: protected"
        } else {
            text = "AgentNet: tunnel down"
        }
        if !leaks.isEmpty {
            text += " - leak seen"
        }
        statusLine.title = text
        item.button?.toolTip = text
    }
}

let application = NSApplication.shared
let delegate = AppDelegate()
application.delegate = delegate
application.setActivationPolicy(.accessory)
application.run()
