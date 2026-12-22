import EditorBridge
import EditorHost
import Foundation
import NotesCore
import Observation

/// The note list and the note open in the editor. Every operation that touches the store or
/// the editor runs through one serial queue (``enqueue(_:)``), so saves, switches and
/// external reloads never interleave.
///
/// The editor sees each opened note under a fresh token (`noteId` in the bridge), not its file
/// name: the file is renamed when the title changes, and a late `contentChanged` for a note
/// that is no longer open is recognised by its stale token and dropped.
@MainActor
@Observable
final class NotesModel {
    struct Session {
        let token: String
        var noteID: String
        /// What `getMarkdown()` returned right after the last load or save: the editor has
        /// unsaved edits when it returns anything else.
        var baseline: String
        /// The text a save last failed to write. The user has been told about it.
        var unsaved: String?
    }

    private(set) var notes: [Note] = []
    /// Every folder's relative path (see ``NoteStore/folders()``).
    private(set) var folders: [String] = []
    /// The folder row selected in the sidebar (no note opens for it); ⌘N creates there.
    var selectedFolder: String?
    /// The tag the sidebar filters by, `nil` for none.
    var tagFilter: String?
    /// Expanded folder and parent note rows (`NoteTreeNode` ids), for this session.
    var expanded: Set<String> = []
    /// The folder waiting for the Move to Trash confirmation.
    var pendingFolderDeletion: String?
    /// The folder name prompt on screen: a new folder in a parent, or a rename.
    var folderPrompt: FolderPrompt?
    /// The note whose tags are being edited in the Tags sheet.
    var taggedNoteID: String?

    enum FolderPrompt: Equatable {
        case new(parent: String)
        case rename(path: String)
    }
    private(set) var selectedID: String?
    private(set) var isLoaded = false
    var query = ""
    /// The note waiting for the delete confirmation.
    var pendingDeletion: Note?
    /// ``moves`` when the confirmation was asked for: a save can rename the note meanwhile.
    @ObservationIgnored private var movesAtDeletionRequest = 0
    /// The last error, shown in an alert.
    var errorMessage: String?
    /// The notes in the Trash (read when the Trash opens and after each change to it).
    var trashedNotes: [TrashedNote] = []
    var isTrashVisible = false
    /// Days a deleted note stays in the Trash (Settings); `nil`: until emptied.
    var trashRetentionDays: Int? = EditorPreferences.defaultTrashRetentionDays {
        didSet { if trashRetentionDays != oldValue { purgeTrash() } }
    }

    /// The notes matching the search and the tag filter (the flat list).
    var visibleNotes: [Note] {
        NoteSearch.filter(tagFilter.map { NoteTree.notes(notes, taggedWith: $0) } ?? notes, query: query)
    }
    /// The sidebar shows the flat ``visibleNotes`` instead of the tree.
    var isFiltering: Bool { !query.isEmpty || tagFilter != nil }
    var tree: [NoteTreeNode] { NoteTree.build(notes: notes, folders: folders) }
    var allTags: [String] { NoteTree.tags(in: notes) }
    var selectedNote: Note? { notes.first { $0.id == selectedID } }

    @ObservationIgnored private(set) var store: NoteStore?
    @ObservationIgnored let editor: EditorController
    @ObservationIgnored private(set) var session: Session?
    /// Renames and moves so far. An operation holds paths from when it was asked for; by the time
    /// it runs, a save may have renamed the note, or the parent note's folder it is in.
    @ObservationIgnored private(set) var moves = NoteMoves()
    @ObservationIgnored private var watcher: FolderWatcher?
    @ObservationIgnored private var watchTask: Task<Void, Never>?
    @ObservationIgnored private var tail: Task<Void, Never>?
    /// The page may be refusing edits (see ``EditorController/getMarkdown(hold:)``).
    @ObservationIgnored private var isHeld = false
    /// Queued operations that asked for the hold when they were called: it is not released before
    /// the last one ran.
    @ObservationIgnored private var holding = 0
    @ObservationIgnored var purgeTask: Task<Void, Never>?

    private static let lastOpenKey = "lastOpenNotePath"

    init(editor: EditorController) {
        self.editor = editor
    }

    // MARK: - Lifecycle

    /// Opens the notes folder (creating it), starts watching it and restores the last open note.
    /// Also used to switch folders: everything enqueued before (a flush of the open note)
    /// still runs against the previous folder.
    func start(folder: URL) {
        let store = NoteStore(folder: folder)
        enqueue { try await self.load(store) }
    }

    private func load(_ store: NoteStore) async throws {
        self.store = store
        try await store.prepare()
        try await reloadList()
        isLoaded = true
        startWatching(store.folder)
        await reloadTrash()
        startTrashPurging()
        if let id = restorableNoteID() ?? notes.first?.id {
            try await open(id)
        }
    }

    /// Saves the open note, leaves the current folder and opens `folder` instead. When the note
    /// cannot be saved, the current folder and the text on screen stay, and `onFailure` runs.
    func switchFolder(to folder: URL, onSwitch: @escaping @MainActor () -> Void, onFailure: @escaping @MainActor () -> Void) {
        guard folder.standardizedFileURL != store?.folder else { return }
        enqueue(holdingEdits: true) {
            do {
                try await self.flushOpenNote(hold: true)
            } catch {
                onFailure()
                throw error
            }
            onSwitch()
            // Hidden and still held until the new folder's note replaces the text; without one,
            // enqueue(_:) empties the page.
            await self.closeSession()
            self.selectedID = nil
            self.stopWatching()
            self.notes = []
            self.folders = []
            self.selectedFolder = nil
            self.tagFilter = nil
            self.expanded = []
            self.trashedNotes = []
            self.isLoaded = false
            try await self.load(NoteStore(folder: folder))
        }
    }

    /// The folder of the store in use.
    var folder: URL? { store?.folder }

    /// Saves pending edits of the open note. Awaitable, for window close and quit. Returns the
    /// error, for the caller to show, when they are not on disk: quitting now would lose them.
    @discardableResult
    func flush() async -> (any Error)? {
        var failure: (any Error)?
        await enqueue {
            do { try await self.flushOpenNote() } catch { failure = error }
        }.value
        return failure
    }

    /// Waits until every operation enqueued so far has finished.
    func flushQueue() async {
        await tail?.value
    }

    // MARK: - User actions

    func select(_ id: String?) {
        guard let id else { return }
        if let folder = NoteTreeNode.folderPath(inID: id) {
            selectedFolder = folder
            return
        }
        selectedFolder = nil
        guard id != session?.noteID else { return }
        selectedID = id
        let since = moves.count
        enqueue {
            try await self.flushOpenNote()
            try await self.open(self.moves.current(id, since: since))
            await self.editor.focus()
        }
    }

    /// A new note in `folder`; by default the selected folder, else the selected note's folder.
    func newNote(in folder: String? = nil) {
        guard let store else { return }
        let folder = folder ?? selectedFolder ?? selectedNote?.folder ?? ""
        query = ""
        tagFilter = nil
        expandAncestors(of: NotePath.join(folder, "x"))
        let since = moves.count
        enqueue(holdingEdits: true) {
            try await self.flushOpenNote(hold: true)
            let note = try await store.createNote(inFolder: self.moves.current(folder, since: since))
            self.selectedFolder = nil
            try await self.reloadList()
            try await self.open(note.id)
            await self.editor.focus()
        }
    }

    func requestDeletion(of id: String? = nil) {
        pendingDeletion = notes.first { $0.id == (id ?? selectedID) }
        movesAtDeletionRequest = moves.count
    }

    /// Moves the note waiting in ``pendingDeletion`` (with its subnotes) to the Trash.
    func confirmDeletion() {
        guard let note = pendingDeletion else { return }
        pendingDeletion = nil
        trash(note.id, since: movesAtDeletionRequest) { try await $0.trash($1) }
    }

    /// Moves a note or folder to the Trash. When the open note is in it, that note is saved first
    /// and a neighbour opens, or the editor clears.
    func trash(_ item: String, since: Int, _ operation: @escaping @MainActor (NoteStore, String) async throws -> Void) {
        guard let store else { return }
        enqueue(holdingEdits: true) {
            if self.isOpen(inside: self.moves.current(item, since: since)) {
                // On a conflict the file holds text the user has not seen: it stays.
                guard try await self.flushOpenNote(hold: true) else { return }
            }
            let path = self.moves.current(item, since: since)
            let next = NoteTree.neighbour(of: path, in: self.notes)
            let wasOpen = self.isOpen(inside: path)
            try await operation(store, path)
            if wasOpen { await self.closeSession() }
            if let folder = self.selectedFolder, NotePath.isSameOrInside(folder, NotePath.stem(of: path)) { self.selectedFolder = nil }
            try await self.reloadList()
            await self.reloadTrash()
            if wasOpen || self.selectedID == nil {
                if let next { try await self.open(next) } else { await self.clearSelection() }
            }
        }
    }

    // MARK: - Editor events

    /// `contentChanged` from the page (already debounced there): saves the open note.
    func contentChanged(_ change: ContentChangedPayload) {
        guard change.noteId == session?.token else { return }
        enqueue {
            guard change.noteId == self.session?.token else { return }
            let isKnown = change.markdown == self.session?.unsaved
            do {
                try await self.save(change.markdown)
            } catch where isKnown {
                Log.app.error("notes: still not saved: \(error.localizedDescription, privacy: .public)")
            }
        }
    }

    // MARK: - Queue

    /// Runs `operation` after every operation enqueued before it. Errors go to the alert, and
    /// the selection goes back to the note in the editor.
    ///
    /// With `holdingEdits` the page refuses edits from this call on, not only when the operation's
    /// turn comes: what is typed after New Note must not land in the note on screen. A hold that no
    /// `setNote` ended is released after the operation, whether it worked or not.
    @discardableResult
    func enqueue(holdingEdits: Bool = false, _ operation: @escaping @MainActor () async throws -> Void) -> Task<Void, Never> {
        let previous = tail
        if holdingEdits { holding += 1 }
        let hold = holdingEdits ? Task { _ = try? await self.readEditor(hold: true) } : nil
        let task = Task { @MainActor in
            await previous?.value
            await hold?.value
            do {
                try await operation()
            } catch {
                Log.app.error("notes: \(error.localizedDescription, privacy: .public)")
                self.errorMessage = error.localizedDescription
                if let session = self.session {
                    self.selectedID = session.noteID
                } else if self.selectedID != nil {
                    await self.clearSelection()
                }
            }
            if holdingEdits { self.holding -= 1 }
            if self.isHeld, self.holding == 0 {
                if self.session == nil { await self.clearSelection() }
                self.isHeld = false
                await self.editor.releaseHold()
            }
        }
        tail = task
        return task
    }

    // MARK: - Editor

    /// The editor's Markdown. With `hold`, for the last read before another note is shown: the page
    /// refuses edits from this read on, so none is left behind.
    func readEditor(hold: Bool = false) async throws -> String {
        if hold { isHeld = true } // Also when the call fails: the page may have got it.
        return try await editor.getMarkdown(hold: hold)
    }

    private func show(noteID token: String, _ markdown: String) async throws {
        try await editor.setNote(noteId: token, markdown: markdown)
        isHeld = false
    }

    // MARK: - Steps (run inside the queue)

    /// Reads the note first: when that fails, the open note stays open and editable.
    func open(_ id: String) async throws {
        guard let store else { return }
        let since = moves.count
        let note = try await store.open(id)
        if session?.noteID != id { try await flushOpenNote(hold: true) } // What was typed while it was read.
        let id = moves.current(id, since: since)
        let previous = session?.noteID
        let token = UUID().uuidString
        // When this fails nobody knows what the page shows: without a session, enqueue(_:) empties it.
        session = nil
        try await show(noteID: token, note.body)
        // Before anything else can fail: from here on, what is typed belongs to this note.
        session = Session(token: token, noteID: id, baseline: note.body)
        selectedID = id
        expandAncestors(of: id)
        rememberOpenNote()
        if let previous, previous != id { await store.close(previous) }
        // The adapter may normalise the Markdown; its own output is the baseline.
        session?.baseline = try await readEditor()
    }

    private func rememberOpenNote() {
        guard let store, let session else { return }
        let url = store.folder.appending(path: session.noteID, directoryHint: .notDirectory)
        AppModel.defaults.set(url.path(percentEncoded: false), forKey: Self.lastOpenKey)
    }

    /// Whether the open note is the note or folder at `path`, or inside it.
    func isOpen(inside path: String) -> Bool {
        session.map { NotePath.isSameOrInside(NotePath.stem(of: $0.noteID), NotePath.stem(of: path)) } ?? false
    }

    /// Returns `false` when the edits went to a conflict copy.
    @discardableResult
    func flushOpenNote(hold: Bool = false) async throws -> Bool {
        guard let session else { return true }
        let markdown = try await readEditor(hold: hold)
        return markdown == session.baseline ? true : try await save(markdown)
    }

    /// Returns `false` when the edits went to a conflict copy.
    @discardableResult
    func save(_ markdown: String) async throws -> Bool {
        guard let store, let current = session else { return true }
        var isConflict = false
        let outcome: NoteStore.SaveOutcome
        do {
            outcome = try await store.save(current.noteID, markdown: markdown)
        } catch {
            session?.unsaved = markdown
            throw error
        }
        session?.unsaved = nil
        switch outcome {
        case .saved(let note):
            session?.baseline = markdown
            followMove(from: current.noteID, to: note.id)
        case .conflict(let original, let copy):
            // The file changed elsewhere: it keeps that version, the edits on screen now
            // belong to the copy.
            Log.app.notice("notes: conflict on \(original.id, privacy: .private), edits saved to \(copy.id, privacy: .private)")
            await store.close(current.noteID)
            session?.noteID = copy.id
            session?.baseline = markdown
            // Not when another note was clicked meanwhile.
            if selectedID == current.noteID { selectedID = copy.id }
            isConflict = true
            errorMessage = L("“\(original.title)” changed in another app. Your edits were saved as “\(copy.id)”.")
        }
        try await reloadList()
        return !isConflict
    }

    /// Follows a rename or move of a note or folder in everything that holds a path. The open
    /// note stays in the editor; the store follows its files by itself.
    func followMove(from old: String, to new: String) {
        guard old != new else { return }
        func follow(_ path: String) -> String { NoteTree.remap(path, from: old, to: new) }
        moves.append(from: old, to: new)
        if let id = session?.noteID { session?.noteID = follow(id) }
        rememberOpenNote()
        // The selection can be a subnote clicked meanwhile: its path changed with the parent's.
        selectedID = selectedID.map(follow)
        selectedFolder = selectedFolder.map(follow)
        taggedNoteID = taggedNoteID.map(follow)
        pendingFolderDeletion = pendingFolderDeletion.map(follow)
        expanded = Set(expanded.map { NoteTreeNode.folderPath(inID: $0).map { NoteTreeNode.folderID(follow($0)) } ?? follow($0) })
    }

    func reloadList() async throws {
        guard let store else { return }
        notes = try await store.list()
        folders = try await store.folders()
        if let tagFilter, !allTags.contains(where: { $0.caseInsensitiveCompare(tagFilter) == .orderedSame }) {
            self.tagFilter = nil
        }
    }

    func closeSession() async {
        if let id = session?.noteID, let store {
            await store.close(id)
        }
        session = nil
    }

    /// Closes the open note and empties the editor, so no deleted or closed note's text stays
    /// on the page. The fresh token makes any late `contentChanged` stale.
    func clearSelection() async {
        await closeSession()
        selectedID = nil
        // The page is hidden now: no more keys go to it.
        if editor.hasKeyboardFocus { editor.webView.window?.makeFirstResponder(nil) }
        do {
            try await show(noteID: UUID().uuidString, "")
        } catch {
            Log.app.error("notes: clearing the editor failed: \(error.localizedDescription, privacy: .public)")
        }
    }

    func stopWatching() {
        watchTask?.cancel()
        watcher?.stop()
        watcher = nil
        watchTask = nil
    }

    func setWatcher(_ watcher: FolderWatcher, task: Task<Void, Never>) {
        watchTask?.cancel()
        self.watcher?.stop()
        self.watcher = watcher
        watchTask = task
    }

    private func restorableNoteID() -> String? {
        guard let store, let path = AppModel.defaults.string(forKey: Self.lastOpenKey) else { return nil }
        // The id is the path relative to the notes folder, subfolders included.
        let file = URL(filePath: path).standardizedFileURL.path(percentEncoded: false)
        let root = store.folder.standardizedFileURL.path(percentEncoded: false)
        let prefix = root.hasSuffix("/") ? root : root + "/"
        guard file.hasPrefix(prefix) else { return nil }
        let id = String(file.dropFirst(prefix.count))
        return notes.first { $0.id == id }?.id
    }
}
