import AppKit

/// Owns the app model and starts the editor (or, in Debug builds, the self-test). Flushes
/// unsaved edits before the app quits, and asks first when they cannot be saved.
@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    let model = AppModel()

    func applicationDidFinishLaunching(_ notification: Notification) {
        Log.app.info("launched \(Bundle.main.shortVersion, privacy: .public) (\(Bundle.main.buildNumber, privacy: .public))")
        #if DEBUG
        if let request = SelfTest.request {
            SelfTest.start(request, model: model)
            return
        }
        DebugAutomation.install(model: model)
        #endif
        model.start()
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        true
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        // Asked again while the first request waits for the save or the alert: that one decides.
        guard !model.isQuitting else { return .terminateCancel }
        model.isQuitting = true
        Task {
            if let error = await model.notes.flush(), !confirmQuit(losingChanges: error) {
                model.isQuitting = false
                sender.reply(toApplicationShouldTerminate: false)
                // Closing the last window also gets here: the text on screen needs it back.
                model.openMainWindow?()
                return
            }
            await model.ai.shutdown()
            sender.reply(toApplicationShouldTerminate: true)
        }
        return .terminateLater
    }

    /// The open note could not be saved. Returns whether to quit and lose the changes.
    private func confirmQuit(losingChanges error: any Error) -> Bool {
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = L("Your last changes to “\(model.notes.selectedNote?.title ?? "")” could not be saved.")
        alert.informativeText = error.localizedDescription + "\n\n" + L("If you quit now, they will be lost.")
        model.notes.errorMessage = nil // This alert says it.
        alert.addButton(withTitle: L("Cancel"))
        alert.addButton(withTitle: L("Quit Anyway")).hasDestructiveAction = true
        return alert.runModal() == .alertSecondButtonReturn
    }
}
