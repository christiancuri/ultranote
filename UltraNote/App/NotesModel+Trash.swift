import Foundation
import NotesCore

/// The Trash: deleted notes wait in the notes folder's `.trash/` for
/// ``NotesModel/trashRetentionDays`` days (Settings), then go for good.
extension NotesModel {
    /// Reads the Trash's entries again.
    func reloadTrash() async {
        guard let store else { return }
        trashedNotes = await store.trashedNotes()
    }

    func showTrash() {
        enqueue { await self.reloadTrash() }
        isTrashVisible = true
    }

    /// Puts a note back and opens it, or a folder back and selects it.
    func restore(_ trashed: TrashedNote) {
        guard let store else { return }
        let since = moves.count
        enqueue {
            let before = Set(self.folders)
            let note = try await store.restore(trashed.id)
            await self.reloadTrash()
            try await self.flushOpenNote()
            try await self.reloadList()
            if let note {
                try await self.open(self.moves.current(note.id, since: since))
            } else if let path = self.folders.filter({ !before.contains($0) }).min(by: { $0.count < $1.count }) {
                // The restored folder: the outermost one that was not there before.
                self.expandAncestors(of: path)
                self.selectedFolder = path
            }
        }
    }

    func deletePermanently(_ trashed: TrashedNote) {
        guard let store else { return }
        enqueue {
            try await store.deletePermanently(trashed.id)
            await self.reloadTrash()
        }
    }

    func emptyTrash() {
        guard let store else { return }
        enqueue {
            try await store.emptyTrash()
            await self.reloadTrash()
        }
    }

    /// Removes what is older than the retention. Runs after the folder opens and every hour.
    func purgeTrash() {
        guard let store, let days = trashRetentionDays else { return }
        enqueue {
            let removed = await store.purgeTrash(olderThan: days)
            if removed > 0 {
                Log.app.notice("trash: removed \(removed) expired note(s)")
                await self.reloadTrash()
            }
        }
    }

    /// Hourly ``purgeTrash()``, for an app that stays open for days.
    func startTrashPurging() {
        purgeTask?.cancel()
        purgeTask = Task { [weak self] in
            while !Task.isCancelled {
                self?.purgeTrash()
                try? await Task.sleep(for: .seconds(3600))
            }
        }
    }
}
