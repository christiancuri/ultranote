import Foundation
import NotesCore

/// Folders, parent notes, moves and tags. Every operation runs on the queue, on the paths its
/// items have by then (``moves``).
extension NotesModel {
    // MARK: - Folders

    /// Creates a folder in `parent` (`""` for the top level) and selects it.
    func newFolder(named name: String, in parent: String = "") {
        guard let store else { return }
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty else { return }
        query = ""
        tagFilter = nil
        let since = moves.count
        enqueue {
            let path = try await store.createFolder(named: name, in: self.moves.current(parent, since: since))
            try await self.reloadList()
            self.expandAncestors(of: path)
            self.selectedFolder = path
        }
    }

    func renameFolder(_ path: String, to name: String) {
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty else { return }
        relocate(path) { try await $0.renameFolder($1(path), to: name) }
    }

    func moveFolder(_ path: String, into destination: String) {
        relocate(path) { try await $0.moveFolder($1(path), into: $1(destination)) }
    }

    func moveNote(_ id: String, toFolder folder: String) {
        relocate(id) { try await $0.moveNote($1(id), toFolder: $1(folder)).id }
    }

    /// Moves a note or folder (a sidebar row id) under a note: into its children folder,
    /// which is created when needed.
    func move(_ item: String, underNote noteID: String) {
        let itemPath = NoteTreeNode.folderPath(inID: item) ?? item
        // A note never goes under itself or one of its own children.
        guard !NotePath.isSameOrInside(NotePath.stem(of: noteID), NotePath.stem(of: itemPath)) else { return }
        relocate(itemPath) { store, current in
            let children = try await store.childrenFolder(of: current(noteID))
            let new = NoteTreeNode.folderPath(inID: item) != nil
                ? try await store.moveFolder(current(itemPath), into: children)
                : try await store.moveNote(current(itemPath), toFolder: children).id
            self.expanded.insert(current(noteID))
            return new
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
        let since = moves.count
        enqueue(holdingEdits: true) {
            try await self.flushOpenNote(hold: true)
            let parent = self.moves.current(noteID, since: since)
            let note = try await store.createChild(of: parent)
            try await self.reloadList()
            self.expanded.insert(parent)
            self.selectedFolder = nil
            try await self.open(note.id)
            await self.editor.focus()
        }
    }

    // MARK: - Trash

    func requestFolderDeletion(_ path: String) {
        pendingFolderDeletion = path
    }

    /// Moves the folder waiting in ``pendingFolderDeletion`` (with everything in it) to the Trash.
    func confirmFolderDeletion() {
        guard let path = pendingFolderDeletion else { return }
        pendingFolderDeletion = nil
        trash(path, since: moves.count) { try await $0.trashFolder($1) }
    }

    // MARK: - Tags

    /// Replaces a note's tags (front matter only; the editor's text is untouched).
    func setTags(_ tags: [String], for id: String) {
        guard let store else { return }
        let since = moves.count
        enqueue {
            try await self.flushOpenNote()
            _ = try await store.setTags(Self.cleanTags(tags), for: self.moves.current(id, since: since))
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

    /// Runs a move of the note or folder at `item`, which returns its new path. `operation` gets
    /// the store and a function giving where a path is now. The open note stays in the editor.
    private func relocate(
        _ item: String,
        _ operation: @escaping @MainActor (NoteStore, @MainActor (String) -> String) async throws -> String
    ) {
        guard let store else { return }
        let since = moves.count
        enqueue {
            try await self.flushOpenNote()
            let old = self.moves.current(item, since: since)
            let new: String
            do {
                new = try await operation(store) { self.moves.current($0, since: since) }
            } catch {
                try await self.reloadList()
                throw error
            }
            self.followMove(from: old, to: new)
            try await self.reloadList()
            self.expandAncestors(of: new)
        }
    }
}
