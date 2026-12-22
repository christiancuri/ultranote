import Foundation

/// Folders and parent notes.
///
/// Every new or moved name is unique among the entries of its destination, counting a note
/// `X.md` and a folder `X/` as the same name, so an unrelated note and folder never pair up as
/// a parent note by accident. `createChild(of:)` is the one place that pairs them on purpose.
extension NoteStore {
    /// Creates a folder named after `name` (sanitized like a file name) inside `parent`
    /// (`""` for the top level). Returns its relative path.
    public func createFolder(named name: String, in parent: String = "") throws -> String {
        let parent = try existingFolder(parent)
        let path = NotePath.join(parent, freeStem(NoteFileName.base(for: name), in: parent))
        try fileManager.createDirectory(at: folderURL(path), withIntermediateDirectories: false)
        return path
    }

    /// Renames a folder in place. When it is a parent note's folder, the note file is renamed
    /// with it so they stay paired (the next title change renames both after the title).
    /// Returns the new relative path.
    public func renameFolder(_ path: String, to name: String) throws -> String {
        let path = try existingFolder(path, allowRoot: false)
        let parent = NotePath.parent(of: path)
        let oldName = NotePath.name(of: path)
        let base = NoteFileName.base(for: name)
        // The unchanged name may follow an older rule: confirming it is not a rename.
        if name == oldName || base == oldName { return path }
        let stem = freeStem(base, in: parent, excluding: [oldName.lowercased()])
        return try moveFolderItems(path, into: parent, stem: stem)
    }

    /// Moves a note (and a parent note's folder) into `folder`, keeping its name unless it is
    /// taken there. Returns the moved note.
    public func moveNote(_ id: String, toFolder folder: String) throws -> Note {
        let source = try noteURL(id)
        guard isFile(source) else { throw StoreError.noteNotFound(id) }
        let folder = try existingFolder(folder)
        if folder.lowercased() == NotePath.parent(of: id).lowercased() { return try read(id) }
        let children = NotePath.stem(of: id)
        if isDirectory(folderURL(children)), NotePath.isSameOrInside(folder, children) {
            throw StoreError.invalidMove(id)
        }
        let stem = freeStem(NotePath.name(of: children), in: folder)
        return try relocate(id, to: folder, stem: stem)
    }

    /// Moves a folder (with its paired parent note, if any) into `destination`. Refuses to move
    /// it into itself or one of its subfolders. Returns the new relative path.
    public func moveFolder(_ path: String, into destination: String) throws -> String {
        let path = try existingFolder(path, allowRoot: false)
        let destination = try existingFolder(destination)
        guard !NotePath.isSameOrInside(destination, path) else { throw StoreError.invalidMove(path) }
        if destination.lowercased() == NotePath.parent(of: path).lowercased() { return path }
        let stem = freeStem(NotePath.name(of: path), in: destination)
        return try moveFolderItems(path, into: destination, stem: stem)
    }

    /// A new empty note under a note: it goes into the note's sibling folder (`Name/` next to
    /// `Name.md`), created when needed, which makes the note a parent.
    public func createChild(of noteID: String) throws -> Note {
        try createNote(inFolder: try childrenFolder(of: noteID))
    }

    /// The note's children folder (`Name/` next to `Name.md`), created when missing, which
    /// makes the note a parent. Returns its relative path; for moving items under a note.
    public func childrenFolder(of noteID: String) throws -> String {
        let source = try noteURL(noteID)
        guard isFile(source) else { throw StoreError.noteNotFound(noteID) }
        let children = NotePath.stem(of: noteID)
        try fileManager.createDirectory(at: folderURL(children), withIntermediateDirectories: true)
        return children
    }

    /// The parent note paired with a folder (`Project.md` for `Project/`), if there is one.
    public func parentNoteID(ofFolder path: String) -> String? {
        guard !path.isEmpty else { return nil }
        let id = path + "." + NoteFileName.fileExtension
        return isFile(url(for: id)) ? id : nil
    }

    // MARK: - Helpers

    /// A validated folder path that exists on disk.
    func existingFolder(_ path: String, allowRoot: Bool = true) throws -> String {
        let path = try validFolder(path)
        guard allowRoot || !path.isEmpty else { throw StoreError.invalidPath(path) }
        guard isDirectory(folderURL(path)) else { throw StoreError.folderNotFound(path) }
        return path
    }

    /// Moves the folder at `path` to `destination/stem`, and its paired note to
    /// `destination/stem.md`.
    private func moveFolderItems(_ path: String, into destination: String, stem: String) throws -> String {
        if let note = parentNoteID(ofFolder: path) {
            return try relocate(note, to: destination, stem: stem).childrenFolder
        }
        let newPath = NotePath.join(destination, stem)
        try fileManager.moveItem(at: folderURL(path), to: folderURL(newPath))
        rekey(folder: path, to: newPath)
        return newPath
    }
}
