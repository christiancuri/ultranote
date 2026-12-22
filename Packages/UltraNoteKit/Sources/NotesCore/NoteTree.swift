import Foundation

/// One row of the sidebar tree: a plain folder or a note (a parent note has children).
public struct NoteTreeNode: Identifiable, Hashable, Sendable {
    public enum Kind: Hashable, Sendable {
        /// A folder with no paired note, by relative path.
        case folder(String)
        case note(Note)
    }

    public let kind: Kind
    /// `nil` for a leaf. A folder or parent note with nothing in it has `nil` too.
    public let children: [NoteTreeNode]?

    /// `folder:<path>` for a folder, the note id for a note.
    public var id: String {
        switch kind {
        case .folder(let path): Self.folderID(path)
        case .note(let note): note.id
        }
    }

    public static let folderPrefix = "folder:"

    public static func folderID(_ path: String) -> String { folderPrefix + path }

    /// The folder path in a `folder:<path>` id, `nil` for a note id.
    public static func folderPath(inID id: String) -> String? {
        id.hasPrefix(folderPrefix) ? String(id.dropFirst(folderPrefix.count)) : nil
    }
}

/// Builds the sidebar tree from the store's lists.
public enum NoteTree {
    /// Every level: plain folders first (by name), then notes (in the order of `notes`, most
    /// recently modified first from ``NoteStore/list()``). A folder paired with a note of the
    /// same name (`Project.md` + `Project/`) is not a row of its own: its content becomes the
    /// note's children.
    public static func build(notes: [Note], folders: [String]) -> [NoteTreeNode] {
        let folderSet = Set(folders.map { $0.lowercased() })
        let notesByFolder = Dictionary(grouping: notes) { $0.folder.lowercased() }
        let foldersByParent = Dictionary(grouping: folders) { NotePath.parent(of: $0).lowercased() }
        let pairedFolders = Set(notes.map { $0.childrenFolder.lowercased() }.filter(folderSet.contains))

        func level(_ path: String) -> [NoteTreeNode] {
            let key = path.lowercased()
            let subfolders = (foldersByParent[key] ?? [])
                .filter { !pairedFolders.contains($0.lowercased()) }
                .sorted { NotePath.name(of: $0).localizedStandardCompare(NotePath.name(of: $1)) == .orderedAscending }
                .map { NoteTreeNode(kind: .folder($0), children: nonEmpty(level($0))) }
            let leaves = (notesByFolder[key] ?? []).map { note in
                let children = pairedFolders.contains(note.childrenFolder.lowercased()) ? level(note.childrenFolder) : []
                return NoteTreeNode(kind: .note(note), children: nonEmpty(children))
            }
            return subfolders + leaves
        }
        return level("")
    }

    /// Every tag in use, sorted, without case duplicates.
    public static func tags(in notes: [Note]) -> [String] {
        var seen = Set<String>()
        return notes.flatMap(\.tags)
            .filter { seen.insert($0.lowercased()).inserted }
            .sorted { $0.localizedStandardCompare($1) == .orderedAscending }
    }

    /// Notes carrying `tag` (ignoring case).
    public static func notes(_ notes: [Note], taggedWith tag: String) -> [Note] {
        notes.filter { $0.tags.contains { $0.caseInsensitiveCompare(tag) == .orderedSame } }
    }

    /// `id` after the note or folder at `old` (a relative path, `.md` or not) moved to `new`:
    /// the item itself, its paired note or folder, and everything inside follow. Other ids are
    /// returned unchanged.
    public static func remap(_ id: String, from old: String, to new: String) -> String {
        let oldStem = NotePath.stem(of: old)
        let newStem = NotePath.stem(of: new)
        guard oldStem != newStem, !oldStem.isEmpty else { return id }
        let lower = id.lowercased()
        let ext = "." + NoteFileName.fileExtension
        if lower == oldStem.lowercased() + ext { return newStem + ext }
        if lower == oldStem.lowercased() { return newStem }
        if lower.hasPrefix(oldStem.lowercased() + "/") { return newStem + id.dropFirst(oldStem.count) }
        return id
    }

    /// The note that takes the place of the note at `id` (and its subnotes) in the flat list: the
    /// next one, else the last.
    public static func neighbour(of id: String, in notes: [Note]) -> String? {
        func isRemoved(_ note: Note) -> Bool { NotePath.isSameOrInside(NotePath.stem(of: note.id), NotePath.stem(of: id)) }
        guard let index = notes.firstIndex(where: isRemoved) else { return nil }
        return (notes[index...].first { !isRemoved($0) } ?? notes.last { !isRemoved($0) })?.id
    }

    private static func nonEmpty(_ nodes: [NoteTreeNode]) -> [NoteTreeNode]? {
        nodes.isEmpty ? nil : nodes
    }
}

/// Renames in the order they happened, so a path taken before some of them can follow.
public struct NoteMoves: Sendable {
    private var moves: [(old: String, new: String)] = []

    public init() {}

    public var count: Int { moves.count }

    /// Records that the note or folder at `old` is now at `new`. Nothing when they are the same.
    public mutating func append(from old: String, to new: String) {
        if old != new { moves.append((old, new)) }
    }

    /// Where the item that was at `path` after `since` moves is now.
    public func current(_ path: String, since: Int) -> String {
        moves.dropFirst(since).reduce(path) { NoteTree.remap($0, from: $1.old, to: $1.new) }
    }
}
