import Foundation

/// A note, a parent note with its children, or a folder in the notes folder's Trash.
public struct TrashedNote: Identifiable, Hashable, Sendable {
    /// The entry's folder name inside `.trash/`.
    public let id: String
    /// The note's file name when it was deleted; the folder's name for a folder entry.
    public let fileName: String
    /// The note's title; the folder's name for a folder entry.
    public let title: String
    public let snippet: String
    public let deletedAt: Date
    /// A plain folder (no parent note) was trashed.
    public let isFolder: Bool
    /// How many notes the trashed folder holds at any depth (a parent note's children, or a
    /// folder's notes). 0 for a single note.
    public let childCount: Int
    /// The relative folder the entry was trashed from (`""` for the top level); restore puts
    /// it back there.
    public let originalFolder: String

    /// When the Trash removes it for good, for a retention of `days`.
    public func expiry(retentionDays days: Int) -> Date {
        deletedAt.addingTimeInterval(TimeInterval(days) * 86_400)
    }
}

/// The Trash: deleted notes and folders wait in `<notes folder>/.trash/` (hidden, so the list
/// skips it) until they are restored, deleted for good, or older than the retention.
///
/// Each entry is a folder `<deleted at, Unix seconds>-<random>/` holding, under their original
/// names, the note file and/or the folder that was trashed (a parent note brings its children
/// folder; a plain folder comes alone), so the deletion date needs no index that could get out
/// of step. A hidden `.origin` file in the entry holds the relative folder they came from as
/// UTF-8 text (`Work/2026`); it is absent for the top level and for entries made before folders.
extension NoteStore {
    static let trashFolderName = ".trash"
    static let originFileName = ".origin"

    public nonisolated var trashFolder: URL {
        folder.appending(path: Self.trashFolderName, directoryHint: .isDirectory)
    }

    /// Moves a note into the Trash; a parent note's children folder goes into the same entry.
    public func trash(_ id: String, now: Date = .now) throws {
        let source = try noteURL(id)
        guard isFile(source) else { throw StoreError.noteNotFound(id) }
        let children = NotePath.stem(of: id)
        var items = [source]
        if isDirectory(folderURL(children)) { items.append(folderURL(children)) }
        try moveToTrash(items, from: NotePath.parent(of: id), now: now)
        known[id] = nil
        forget(folder: children)
    }

    /// Moves a folder and everything in it into the Trash as one entry. When it is a parent
    /// note's folder, the note goes with it.
    public func trashFolder(_ path: String, now: Date = .now) throws {
        let path = try existingFolder(path, allowRoot: false)
        if let note = parentNoteID(ofFolder: path) { return try trash(note, now: now) }
        try moveToTrash([folderURL(path)], from: NotePath.parent(of: path), now: now)
        forget(folder: path)
    }

    /// What is in the Trash, most recently deleted first. Unreadable entries are skipped.
    public func trashedNotes() -> [TrashedNote] {
        let entries = (try? fileManager.contentsOfDirectory(at: trashFolder, includingPropertiesForKeys: nil, options: .skipsHiddenFiles)) ?? []
        return entries.compactMap(trashedNote(at:))
            .sorted { ($0.deletedAt, $1.title) > ($1.deletedAt, $0.title) }
    }

    /// Puts an entry back in the folder it came from (recreated when needed; the top level when
    /// that fails), under a free name if its old one is taken there. Returns the note, or `nil`
    /// for a plain folder entry.
    @discardableResult
    public func restore(_ trashedID: String) throws -> Note? {
        let entry = try trashEntry(trashedID)
        let file = noteFile(in: entry)
        let directory = subfolder(in: entry)
        guard let main = file ?? directory else { throw StoreError.noteNotFound(trashedID) }
        var destination = (try? validFolder(origin(of: entry))) ?? ""
        if (try? fileManager.createDirectory(at: folderURL(destination), withIntermediateDirectories: true)) == nil
            || !isDirectory(folderURL(destination)) {
            destination = ""
        }
        let stem = freeStem(NotePath.stem(of: main.lastPathComponent), in: destination)
        var restored: Note?
        if let file {
            let id = NotePath.join(destination, stem + "." + NoteFileName.fileExtension)
            try fileManager.moveItem(at: file, to: url(for: id))
            if let directory {
                try fileManager.moveItem(at: directory, to: folderURL(NotePath.join(destination, stem)))
            }
            restored = try read(id)
        } else if let directory {
            try fileManager.moveItem(at: directory, to: folderURL(NotePath.join(destination, stem)))
        }
        // An entry made by hand can hold more than was restored: then it stays.
        if noteFile(in: entry) == nil, subfolder(in: entry) == nil { try? fileManager.removeItem(at: entry) }
        return restored
    }

    /// Deletes one Trash entry for good.
    public func deletePermanently(_ trashedID: String) throws {
        try fileManager.removeItem(at: try trashEntry(trashedID))
    }

    /// Deletes everything in the Trash for good.
    public func emptyTrash() throws {
        for note in trashedNotes() {
            try deletePermanently(note.id)
        }
    }

    /// Deletes the entries deleted more than `days` days before `now`. Returns how many.
    @discardableResult
    public func purgeTrash(olderThan days: Int, now: Date = .now) -> Int {
        let expired = trashedNotes().filter { $0.expiry(retentionDays: days) <= now }
        return expired.reduce(0) { count, note in
            (try? deletePermanently(note.id)) == nil ? count : count + 1
        }
    }

    /// `<Unix seconds>-<random>`.
    static func entryName(deletedAt date: Date, random: String) -> String {
        "\(Int(date.timeIntervalSince1970))-\(random.lowercased())"
    }

    /// The deletion date in an entry's name, `nil` for a folder the app did not name.
    static func deletionDate(ofEntry name: String) -> Date? {
        guard let stamp = name.split(separator: "-", maxSplits: 1).first, let seconds = Int(stamp) else { return nil }
        return Date(timeIntervalSince1970: TimeInterval(seconds))
    }

    /// The folder in the text of an `.origin` file.
    static func originFolder(_ text: String) -> String {
        text.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private func trashedNote(at entry: URL) -> TrashedNote? {
        let file = noteFile(in: entry)
        let directory = subfolder(in: entry)
        let name = entry.lastPathComponent
        let created = (try? entry.resourceValues(forKeys: [.creationDateKey]).creationDate) ?? .distantPast
        let deletedAt = Self.deletionDate(ofEntry: name) ?? created
        let childCount = directory.map(noteCount(in:)) ?? 0
        let origin = origin(of: entry)
        if let file, let data = try? Data(contentsOf: file) {
            let note = Note(url: file, markdown: NoteEncoding.text(of: data), modified: deletedAt)
            return TrashedNote(
                id: name, fileName: file.lastPathComponent, title: note.title, snippet: note.snippet,
                deletedAt: deletedAt, isFolder: false, childCount: childCount, originalFolder: origin
            )
        }
        guard let directory else { return nil }
        return TrashedNote(
            id: name, fileName: directory.lastPathComponent, title: directory.lastPathComponent, snippet: "",
            deletedAt: deletedAt, isFolder: true, childCount: childCount, originalFolder: origin
        )
    }

    private func moveToTrash(_ items: [URL], from origin: String, now: Date) throws {
        let entry = trashFolder.appending(
            path: Self.entryName(deletedAt: now, random: String(UUID().uuidString.prefix(8))),
            directoryHint: .isDirectory
        )
        try fileManager.createDirectory(at: entry, withIntermediateDirectories: true)
        var moved: [(URL, URL)] = []
        do {
            if !origin.isEmpty {
                try Data(origin.utf8).write(to: entry.appending(path: Self.originFileName))
            }
            for item in items {
                let target = entry.appending(path: item.lastPathComponent)
                try fileManager.moveItem(at: item, to: target)
                moved.append((item, target))
            }
        } catch {
            for (item, target) in moved.reversed() { try? fileManager.moveItem(at: target, to: item) }
            try? fileManager.removeItem(at: entry)
            throw error
        }
    }

    private func trashEntry(_ trashedID: String) throws -> URL {
        guard !trashedID.isEmpty, !trashedID.contains("/"), trashedID != ".", trashedID != ".." else {
            throw StoreError.noteNotFound(trashedID)
        }
        return trashFolder.appending(path: trashedID, directoryHint: .isDirectory)
    }

    private func origin(of entry: URL) -> String {
        guard let data = try? Data(contentsOf: entry.appending(path: Self.originFileName)) else { return "" }
        return Self.originFolder(NoteEncoding.text(of: data))
    }

    /// Stops tracking the notes inside a folder that left the notes folder.
    private func forget(folder path: String) {
        for key in known.keys where key.hasPrefix(path + "/") { known[key] = nil }
    }

    private func noteFile(in entry: URL) -> URL? {
        let files = try? fileManager.contentsOfDirectory(at: entry, includingPropertiesForKeys: nil, options: .skipsHiddenFiles)
        return files?.first { $0.pathExtension.lowercased() == NoteFileName.fileExtension && isFile($0) }
    }

    private func subfolder(in entry: URL) -> URL? {
        let files = try? fileManager.contentsOfDirectory(at: entry, includingPropertiesForKeys: nil, options: .skipsHiddenFiles)
        return files?.first { isDirectory($0) }
    }

    private func noteCount(in directory: URL) -> Int {
        let enumerator = fileManager.enumerator(at: directory, includingPropertiesForKeys: nil, options: .skipsHiddenFiles)
        var count = 0
        while let item = enumerator?.nextObject() as? URL {
            if item.pathExtension.lowercased() == NoteFileName.fileExtension, isFile(item) { count += 1 }
        }
        return count
    }
}
