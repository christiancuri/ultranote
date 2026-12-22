import Foundation
import NotesCore

/// Folders, parent notes, moves and tags. Every operation runs on the queue; one that moves
/// the open note (or a folder holding it) closes it first and reopens it at its new path.
extension NotesModel {
    // MARK: - Folders

    /// Creates a folder in `parent` (`""` for the top level) and selects it.
    func newFolder(named name: String, in parent: String = "") {
        guard let store else { return }
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty else { return }
        query = ""
        tagFilter = nil
        enqueue {
            let path = try await store.createFolder(named: name, in: parent)
            try await self.reloadList()
            self.expandAncestors(of: path)
            self.selectedFolder = path
        }
    }

    func renameFolder(_ path: String, to name: String) {
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty else { return }
        relocate(path) { try await $0.renameFolder(path, to: name) }
    }

    func moveFolder(_ path: String, into destination: String) {
        relocate(path) { try await $0.moveFolder(path, into: destination) }
    }

    func moveNote(_ id: String, toFolder folder: String) {
        relocate(id) { try await $0.moveNote(id, toFolder: folder).id }
    }

    /// Moves a note or folder (a sidebar row id) under a note: into its children folder,
    /// which is created when needed.
    func move(_ item: String, underNote noteID: String) {
        guard let store else { return }
        let itemPath = NoteTreeNode.folderPath(inID: item) ?? item
        // A note never goes under itself or one of its own children.
        guard !NotePath.isSameOrInside(NotePath.stem(of: noteID), NotePath.stem(of: itemPath)) else { return }
        relocate(itemPath) { _ in
            let children = try await store.childrenFolder(of: noteID)
            if NoteTreeNode.folderPath(inID: item) != nil {
                return try await store.moveFolder(itemPath, into: children)
            }
            return try await store.moveNote(itemPath, toFolder: children).id
        } then: {
            self.expanded.insert(noteID)
        }
    }

    /// Drag and drop of a sidebar row id onto a folder (`nil`: the top level) or a note.
    /// Returns whether the drop is accepted.
    @discardableResult
    func drop(_ item: String, onto target: String?) -> Bool {
        let isFolder = NoteTreeNode.folderPath(inID: item).map(folders.contains) ?? false
        guard item != target, isFolder || notes.contains(where: { $0.id == item }) else {
            return false
        }
        if let target, NoteTreeNode.folderPath(inID: target) == nil {
            move(item, underNote: target)
            return true
        }
        let destination = target.flatMap(NoteTreeNode.folderPath(inID:)) ?? ""
        if let folder = NoteTreeNode.folderPath(inID: item) {
            guard !NotePath.isSameOrInside(destination, folder) else { return false }
            moveFolder(folder, into: destination)
        } else {
            moveNote(item, toFolder: destination)
        }
        if !destination.isEmpty { expanded.insert(NoteTreeNode.folderID(destination)) }
        return true
    }

    /// A new note under `noteID`, opened for typing.
    func newChild(of noteID: String) {
        guard let store else { return }
        query = ""
        tagFilter = nil
        enqueue {
            try await self.flushOpenNote()
            // The open note may be the parent: its id does not change.
            let note = try await store.createChild(of: noteID)
            try await self.reloadList()
            self.expanded.insert(noteID)
            self.selectedFolder = nil
            try await self.open(note.id)
            await self.editor.focus()
        }
    }

    // MARK: - Trash

    func requestFolderDeletion(_ path: String) {
        pendingFolderDeletion = path
    }

    /// Moves the folder waiting in ``pendingFolderDeletion`` (with everything in it) to the
    /// Trash. When the open note was inside, the next note opens, or the editor clears.
    func confirmFolderDeletion() {
        guard let path = pendingFolderDeletion, let store else { return }
        pendingFolderDeletion = nil
        enqueue {
            try await self.flushOpenNote()
            let wasOpen = self.session.map { NotePath.isSameOrInside(NotePath.stem(of: $0.noteID), path) } ?? false
            if wasOpen { await self.closeSession() }
            try await store.trashFolder(path)
            if let selected = self.selectedFolder, NotePath.isSameOrInside(selected, path) { self.selectedFolder = nil }
            try await self.reloadList()
            await self.reloadTrash()
            if wasOpen || self.selectedID == nil {
                if let next = self.notes.first?.id { try await self.open(next) } else { await self.clearSelection() }
            }
        }
    }

    // MARK: - Tags

    /// Replaces a note's tags (front matter only; the editor's text is untouched).
    func setTags(_ tags: [String], for id: String) {
        guard let store else { return }
        enqueue {
            try await self.flushOpenNote()
            _ = try await store.setTags(Self.cleanTags(tags), for: id)
            try await self.reloadList()
        }
    }

    /// Trimmed, without a leading `#`, without empty entries and case duplicates.
    static func cleanTags(_ tags: [String]) -> [String] {
        var seen = Set<String>()
        return tags
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines).drop { $0 == "#" }.trimmingCharacters(in: .whitespaces) }
            .filter { !$0.isEmpty && seen.insert($0.lowercased()).inserted }
    }

    /// Filters the sidebar by `tag`, or stops filtering when it already does.
    func toggleTagFilter(_ tag: String) {
        tagFilter = tagFilter?.caseInsensitiveCompare(tag) == .orderedSame ? nil : tag
    }

    // MARK: - Helpers

    /// Expands every folder or parent note row above `path` so it shows in the tree.
    func expandAncestors(of path: String) {
        var folder = NotePath.parent(of: path)
        while !folder.isEmpty {
            expanded.insert(NoteTreeNode.folderID(folder))
            expanded.insert(folder + "." + NoteFileName.fileExtension)
            folder = NotePath.parent(of: folder)
        }
    }

    /// Runs a move of the note or folder at `old` (returning its new path), keeping the open
    /// note, the selected folder and the expanded rows on the moved items.
    private func relocate(
        _ old: String,
        _ operation: @escaping @MainActor (NoteStore) async throws -> String,
        then completion: @escaping @MainActor () -> Void = {}
    ) {
        guard let store else { return }
        enqueue {
            try await self.flushOpenNote()
            let openID = self.session?.noteID
            let affected = openID.map { NotePath.isSameOrInside(NotePath.stem(of: $0), NotePath.stem(of: old)) } ?? false
            if affected { await self.closeSession() }
            let new: String
            do {
                new = try await operation(store)
            } catch {
                try await self.reloadList()
                if affected, let openID { try? await self.open(openID) }
                throw error
            }
            self.expanded = Set(self.expanded.map { Self.remapRowID($0, from: old, to: new) })
            self.selectedFolder = self.selectedFolder.map { NoteTree.remap($0, from: old, to: new) }
            completion()
            try await self.reloadList()
            self.expandAncestors(of: new)
            if affected, let openID {
                try await self.open(NoteTree.remap(openID, from: old, to: new))
            }
        }
    }

    private static func remapRowID(_ id: String, from old: String, to new: String) -> String {
        guard let folder = NoteTreeNode.folderPath(inID: id) else { return NoteTree.remap(id, from: old, to: new) }
        return NoteTreeNode.folderID(NoteTree.remap(folder, from: old, to: new))
    }
}
