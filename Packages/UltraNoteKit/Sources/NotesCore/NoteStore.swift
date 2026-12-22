import Foundation

/// The notes folder: `.md` files in it and in its subfolders. Hidden entries (`.trash`,
/// dotfiles) and `attachments/` folders are ignored at every level.
///
/// Note ids are paths relative to the folder (`Work/Plan.md`, or `Plan.md` at the top level).
/// A note `X.md` with a sibling folder `X/` is a parent note: the folder holds its children,
/// and renaming, moving or trashing the note does the same to the folder.
///
/// The store remembers the bytes it last read or wrote for each note it opened. A save over a
/// file that changed on disk since then is a conflict: the edits go to a `<name> (conflict).md`
/// copy and the file on disk stays as it is. Nothing is overwritten silently.
public actor NoteStore {
    public enum SaveOutcome: Equatable, Sendable {
        /// Written (and renamed when the title changed). The note's id may have changed.
        case saved(Note)
        /// The file changed on disk since it was opened: it was left alone and the edits went
        /// to `copy`.
        case conflict(original: Note, copy: Note)
    }

    /// What is on disk for an open note, compared with what the store last read or wrote.
    public enum DiskState: Equatable, Sendable {
        case unchanged
        case changed(Note)
        case missing
    }

    public enum StoreError: LocalizedError, Equatable {
        case noteNotFound(String)
        case folderNotFound(String)
        /// A path that leaves the notes folder, or names a hidden or `attachments` entry.
        case invalidPath(String)
        /// Moving a folder (or a parent note's folder) into itself or one of its subfolders.
        case invalidMove(String)

        public var errorDescription: String? {
            switch self {
            case .noteNotFound(let id): "The note \(id) is no longer in the notes folder."
            case .folderNotFound(let path): "The folder \(path) is no longer in the notes folder."
            case .invalidPath(let path): "\(path) is not a valid place in the notes folder."
            case .invalidMove(let path): "\(path) cannot be moved into itself."
            }
        }
    }

    public nonisolated let folder: URL
    let fileManager = FileManager.default
    /// Note id → the bytes last read or written, for the notes this store opened.
    var known: [String: Data] = [:]
    /// Notes whose title changed in a save and whose file still has to follow it: a rename that
    /// failed is tried again on the next save.
    private var renameDue: Set<String> = []

    public init(folder: URL) {
        self.folder = folder.standardizedFileURL
    }

    /// `~/Documents/UltraNote`.
    public static var defaultFolder: URL {
        URL.documentsDirectory.appending(path: "UltraNote", directoryHint: .isDirectory)
    }

    /// Creates the folder if it does not exist.
    public func prepare() throws {
        try fileManager.createDirectory(at: folder, withIntermediateDirectories: true)
    }

    /// Every note at every level, most recently modified first.
    public func list() throws -> [Note] {
        var notes: [String] = []
        var folders: [String] = []
        try walk("", notes: &notes, folders: &folders)
        return notes.compactMap { try? read($0) }
            .sorted { ($0.modified, $1.title) > ($1.modified, $0.title) }
    }

    /// Every folder's relative path (`Work`, `Work/2026`), sorted.
    public func folders() throws -> [String] {
        var notes: [String] = []
        var folders: [String] = []
        try walk("", notes: &notes, folders: &folders)
        return folders.sorted { $0.localizedStandardCompare($1) == .orderedAscending }
    }

    /// Reads a note and remembers its bytes as the base for conflict checks. The editor gets
    /// ``Note/body``.
    public func open(_ id: String) throws -> Note {
        let url = try noteURL(id)
        guard isFile(url) else { throw StoreError.noteNotFound(id) }
        known[id] = try Data(contentsOf: url)
        return try read(id)
    }

    /// A new top-level note whose file name follows the title of `markdown`.
    public func create(markdown: String = "") throws -> Note {
        try createNote(markdown: markdown, inFolder: "")
    }

    /// A new note in `folder` (created if missing) whose file name follows the title of
    /// `markdown` (the whole file, front matter allowed).
    public func createNote(markdown: String = "", inFolder folder: String) throws -> Note {
        let folder = try validFolder(folder)
        try fileManager.createDirectory(at: folderURL(folder), withIntermediateDirectories: true)
        let base = NoteFileName.base(for: NoteText.title(of: FrontMatter.split(markdown).body))
        let id = NotePath.join(folder, freeStem(base, in: folder) + ".md")
        let data = Data(markdown.utf8)
        try data.write(to: url(for: id), options: .withoutOverwriting)
        known[id] = data
        return try read(id)
    }

    /// Writes `body` under the note's current front matter atomically, then renames the file
    /// (and a parent's folder) when the title changed. A file whose name never followed its title,
    /// or follows an older naming rule, keeps it until then. An unchanged body keeps the file's
    /// original bytes (line endings, BOM, encoding). When the file changed on disk since it was
    /// opened, writes a conflict copy instead (see ``SaveOutcome/conflict(original:copy:)``).
    public func save(_ id: String, markdown body: String) throws -> SaveOutcome {
        let url = try noteURL(id)
        let onDisk = try? Data(contentsOf: url)
        let base = known[id] ?? onDisk
        let old = base.map { FrontMatter.split(NoteEncoding.text(of: $0)) }
        let data = if let base, let old, Self.isSameText(old.body, body) {
            base
        } else {
            NoteEncoding.data(of: (old?.header ?? "") + body, replacing: base)
        }
        if let onDisk, let base = known[id], onDisk != base, onDisk != data {
            let copy = try writeConflictCopy(of: id, data: data)
            known[id] = onDisk
            return .conflict(original: try read(id), copy: copy)
        }
        if onDisk != data {
            try data.write(to: url, options: .atomic)
        }
        known[id] = data
        let title = NoteText.title(of: body)
        if old.map({ NoteText.title(of: $0.body) }) != title { renameDue.insert(id) }
        guard renameDue.contains(id) else { return .saved(try read(id)) }
        let renamed = try rename(id, to: title)
        renameDue.remove(id)
        return .saved(renamed)
    }

    /// Replaces the note's tags, rewriting only its front matter (removed when nothing else is
    /// in it). The body and the other keys keep their bytes. Like a save, it never overwrites
    /// an external change: the tags are applied to what is on disk.
    public func setTags(_ tags: [String], for id: String) throws -> Note {
        let url = try noteURL(id)
        guard let onDisk = try? Data(contentsOf: url) else { throw StoreError.noteNotFound(id) }
        let updated = NoteEncoding.data(of: FrontMatter.settingTags(tags, in: NoteEncoding.text(of: onDisk)), replacing: onDisk)
        if updated != onDisk {
            try updated.write(to: url, options: .atomic)
        }
        // Keep an open note's conflict base in step when it had no external change pending.
        if known[id] == onDisk { known[id] = updated }
        return try read(id)
    }

    /// Renames a note's file to follow `title` (unique suffix on collision), in its folder.
    /// A parent note's folder is renamed with it.
    public func rename(_ id: String, to title: String) throws -> Note {
        let source = try noteURL(id)
        guard isFile(source) else { throw StoreError.noteNotFound(id) }
        let name = NotePath.name(of: id)
        let base = NoteFileName.base(for: title, currentFileName: name)
        if NoteFileName.fileName(name, follows: base) { return try read(id) }
        let parent = NotePath.parent(of: id)
        let oldStem = NotePath.stem(of: name)
        let stem = freeStem(base, in: parent, excluding: [name.lowercased(), oldStem.lowercased()])
        return try relocate(id, to: parent, stem: stem)
    }

    /// Compares the file on disk with the bytes this store last read or wrote for it.
    public func diskState(of id: String) -> DiskState {
        guard let url = try? noteURL(id), let data = try? Data(contentsOf: url) else { return .missing }
        guard data != known[id], let note = try? read(id) else { return .unchanged }
        return .changed(note)
    }

    /// Stops tracking a note (it is no longer open).
    public func close(_ id: String) {
        known[id] = nil
        renameDue.remove(id)
    }

    // MARK: - Files

    func url(for id: String) -> URL {
        folder.appending(path: id, directoryHint: .notDirectory)
    }

    func folderURL(_ path: String) -> URL {
        path.isEmpty ? folder : folder.appending(path: path, directoryHint: .isDirectory)
    }

    /// The URL of a note id after checking it stays inside the notes folder.
    func noteURL(_ id: String) throws -> URL {
        guard id.lowercased().hasSuffix("." + NoteFileName.fileExtension),
              (try? validFolder(NotePath.parent(of: id))) != nil,
              Self.isValidComponent(NotePath.name(of: id))
        else { throw StoreError.noteNotFound(id) }
        return url(for: id)
    }

    /// `path` without surrounding slashes, after checking every component is a visible,
    /// non-`attachments` name. `""` is the top level.
    func validFolder(_ path: String) throws -> String {
        let trimmed = path.trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        guard !trimmed.isEmpty else { return "" }
        let components = trimmed.split(separator: "/", omittingEmptySubsequences: false).map(String.init)
        guard components.allSatisfy({ Self.isValidComponent($0) && $0.lowercased() != AttachmentStore.directoryName })
        else { throw StoreError.invalidPath(path) }
        return trimmed
    }

    static func isValidComponent(_ name: String) -> Bool {
        !name.isEmpty && !name.hasPrefix(".") && !name.contains("/")
    }

    func isFile(_ url: URL) -> Bool {
        var isDirectory: ObjCBool = false
        return fileManager.fileExists(atPath: url.path(percentEncoded: false), isDirectory: &isDirectory) && !isDirectory.boolValue
    }

    func isDirectory(_ url: URL) -> Bool {
        var isDirectory: ObjCBool = false
        return fileManager.fileExists(atPath: url.path(percentEncoded: false), isDirectory: &isDirectory) && isDirectory.boolValue
    }

    /// Collects note ids and folder paths under `path`, skipping hidden entries, `attachments`
    /// folders, symbolic links and anything that is not a `.md` file or a folder.
    func walk(_ path: String, notes: inout [String], folders: inout [String]) throws {
        let keys: [URLResourceKey] = [.isRegularFileKey, .isDirectoryKey, .isSymbolicLinkKey]
        let entries = try fileManager.contentsOfDirectory(at: folderURL(path), includingPropertiesForKeys: keys, options: .skipsHiddenFiles)
        for entry in entries {
            let name = entry.lastPathComponent
            guard !name.hasPrefix("."), let values = try? entry.resourceValues(forKeys: Set(keys)),
                  values.isSymbolicLink != true
            else { continue }
            let relative = NotePath.join(path, name)
            if values.isDirectory == true {
                guard name.lowercased() != AttachmentStore.directoryName else { continue }
                folders.append(relative)
                try? walk(relative, notes: &notes, folders: &folders)
            } else if values.isRegularFile == true, entry.pathExtension.lowercased() == NoteFileName.fileExtension {
                notes.append(relative)
            }
        }
    }

    /// Lowercased stems of everything in `path` (`x.md` → `x`, folder `x` → `x`), hidden
    /// entries included.
    func takenStems(in path: String) -> Set<String> {
        let names = (try? fileManager.contentsOfDirectory(atPath: folderURL(path).path(percentEncoded: false))) ?? []
        return Set(names.map { NotePath.stem(of: $0).lowercased() })
    }

    /// A stem in `path` such that neither `stem.md` nor a folder `stem` exists.
    func freeStem(_ base: String, in path: String, excluding: Set<String> = []) -> String {
        NoteFileName.uniqueStem(base: base, taken: takenStems(in: path).subtracting(excluding.map { NotePath.stem(of: $0) }))
    }

    func read(_ id: String) throws -> Note {
        let url = url(for: id)
        let data = try Data(contentsOf: url)
        let modified = try url.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate ?? .distantPast
        let isParent = isDirectory(folderURL(NotePath.stem(of: id)))
        return Note(id: id, url: url, markdown: NoteEncoding.text(of: data), modified: modified, isParent: isParent)
    }

    /// Same text but for the line endings: the editor hands back LF for a CRLF file.
    static func isSameText(_ old: String, _ new: String) -> Bool {
        func unified(_ text: String) -> String { text.replacingOccurrences(of: "\r\n", with: "\n") }
        return old.utf8.elementsEqual(new.utf8) || unified(old).utf8.elementsEqual(unified(new).utf8)
    }

    /// Moves a note to `folder/stem.md`, its children folder (when it is a parent) to
    /// `folder/stem/`, and follows the move in the conflict bases.
    func relocate(_ id: String, to folder: String, stem: String) throws -> Note {
        let newID = NotePath.join(folder, stem + "." + NoteFileName.fileExtension)
        let oldChildren = NotePath.stem(of: id)
        let newChildren = NotePath.join(folder, stem)
        let hasChildren = isDirectory(folderURL(oldChildren))
        let data = known[id] ?? (try? Data(contentsOf: url(for: id)))
        try fileManager.moveItem(at: url(for: id), to: url(for: newID))
        if hasChildren {
            do {
                try fileManager.moveItem(at: folderURL(oldChildren), to: folderURL(newChildren))
            } catch {
                try? fileManager.moveItem(at: url(for: newID), to: url(for: id))
                throw error
            }
            rekey(folder: oldChildren, to: newChildren)
        }
        if let known = known.removeValue(forKey: id) { self.known[newID] = known }
        // The file moved. One that cannot be read right now must not look like a failure: the
        // caller would go on with the old path, and its next save would write a second file.
        if let note = try? read(newID) { return note }
        let text = NoteEncoding.text(of: data ?? Data())
        return Note(id: newID, url: url(for: newID), markdown: text, modified: .now, isParent: hasChildren)
    }

    /// Follows a folder move in the conflict bases of the notes inside it.
    func rekey(folder old: String, to new: String) {
        for key in known.keys where key.hasPrefix(old + "/") {
            known[new + key.dropFirst(old.count)] = known.removeValue(forKey: key)
        }
    }

    private func writeConflictCopy(of id: String, data: Data) throws -> Note {
        let parent = NotePath.parent(of: id)
        // A new file: its name follows the current rule even when the original's does not.
        let stem = NoteFileName.base(for: NotePath.stem(of: NotePath.name(of: id)))
        let copyID = NotePath.join(parent, freeStem(stem + NoteFileName.conflictMarker, in: parent) + ".md")
        try data.write(to: url(for: copyID), options: .withoutOverwriting)
        known[copyID] = data
        return try read(copyID)
    }
}
