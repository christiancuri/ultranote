import NotesCore
import SwiftUI

/// The sidebar's context menu for a note, a folder, or empty space (`id` `nil`).
struct SidebarMenu: View {
    let notes: NotesModel
    let id: String?

    var body: some View {
        if let id, let folder = NoteTreeNode.folderPath(inID: id) {
            Button(L("New Note")) { notes.newNote(in: folder) }
            Button(L("New Folder…")) { notes.folderPrompt = .new(parent: folder) }
            Divider()
            Button(L("Rename…")) { notes.folderPrompt = .rename(path: folder) }
            moveMenu(excluding: folder, current: NotePath.parent(of: folder)) { notes.moveFolder(folder, into: $0) }
            Divider()
            Button(L("Move to Trash"), role: .destructive) { notes.requestFolderDeletion(folder) }
        } else if let id, let note = notes.notes.first(where: { $0.id == id }) {
            Button(L("New Subnote")) { notes.newChild(of: note.id) }
            Button(L("Tags…")) { notes.taggedNoteID = note.id }
            moveMenu(excluding: note.childrenFolder, current: note.folder) { notes.moveNote(note.id, toFolder: $0) }
            Divider()
            Button(L("Move to Trash"), role: .destructive) { notes.requestDeletion(of: note.id) }
        } else {
            Button(L("New Note")) { notes.newNote(in: "") }
            Button(L("New Folder…")) { notes.folderPrompt = .new(parent: "") }
        }
    }

    /// "Move to ▸": the top level and every folder, except where the item is and its own
    /// subtree (`excluding`).
    private func moveMenu(excluding own: String, current: String, move: @escaping (String) -> Void) -> some View {
        let targets = notes.folders.filter { !NotePath.isSameOrInside($0, own) && $0 != current }
        return Menu(L("Move to")) {
            Button(L("Top Level")) { move("") }
                .disabled(current.isEmpty)
            if !targets.isEmpty { Divider() }
            ForEach(targets, id: \.self) { folder in
                Button(folder.replacingOccurrences(of: "/", with: " › ")) { move(folder) }
            }
        }
    }
}

/// The folder name prompt, the folder Move to Trash confirmation and the Tags sheet; attached
/// to the window so the File menu reaches them with the sidebar hidden.
struct SidebarDialogs: ViewModifier {
    @Bindable var notes: NotesModel
    @State private var folderName = ""

    func body(content: Content) -> some View {
        content
            .alert(promptTitle, isPresented: promptShown) {
                TextField(L("Name"), text: $folderName)
                Button(promptButton) { submitPrompt() }
                    .keyboardShortcut(.defaultAction)
                Button(L("Cancel"), role: .cancel) { notes.folderPrompt = nil }
            }
            .onChange(of: notes.folderPrompt) { _, prompt in
                if case .rename(let path) = prompt {
                    folderName = NotePath.name(of: path)
                } else {
                    folderName = L("New Folder")
                }
            }
            .confirmationDialog(
                L("Move “\(NotePath.name(of: notes.pendingFolderDeletion ?? ""))” and everything in it to the Trash?"),
                isPresented: Binding(get: { notes.pendingFolderDeletion != nil }, set: { if !$0 { notes.pendingFolderDeletion = nil } })
            ) {
                Button(L("Move to Trash"), role: .destructive) { notes.confirmFolderDeletion() }
                Button(L("Cancel"), role: .cancel) { notes.pendingFolderDeletion = nil }
            } message: {
                Text(notes.trashRetentionDays.map { L("You can restore it from the Trash for \($0) days.") } ?? L("You can restore it from the Trash."))
            }
            .sheet(isPresented: Binding(get: { notes.taggedNoteID != nil }, set: { if !$0 { notes.taggedNoteID = nil } })) {
                if let id = notes.taggedNoteID, let note = notes.notes.first(where: { $0.id == id }) {
                    TagsSheet(note: note, suggestions: notes.allTags) { notes.setTags($0, for: id) }
                }
            }
    }

    private var promptShown: Binding<Bool> {
        Binding(get: { notes.folderPrompt != nil }, set: { if !$0 { notes.folderPrompt = nil } })
    }

    private var promptTitle: String {
        if case .rename = notes.folderPrompt { return L("Rename Folder") }
        return L("New Folder")
    }

    private var promptButton: String {
        if case .rename = notes.folderPrompt { return L("Rename") }
        return L("Create")
    }

    private func submitPrompt() {
        switch notes.folderPrompt {
        case .new(let parent): notes.newFolder(named: folderName, in: parent)
        case .rename(let path): notes.renameFolder(path, to: folderName)
        case nil: break
        }
        notes.folderPrompt = nil
    }
}

/// Edits a note's tags: comma-separated, with the tags already in use one click away.
struct TagsSheet: View {
    let note: Note
    let suggestions: [String]
    let save: ([String]) -> Void
    @State private var text = ""
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(L("Tags for “\(note.title)”"))
                .font(.headline)
            TextField(L("Tags"), text: $text, prompt: Text(L("work, ideas")))
                .textFieldStyle(.roundedBorder)
                .onSubmit(done)
            Text(L("Separate tags with commas."))
                .font(.callout)
                .foregroundStyle(.secondary)
            let unused = suggestions.filter { tag in !current.contains { $0.caseInsensitiveCompare(tag) == .orderedSame } }
            if !unused.isEmpty {
                ScrollView(.horizontal) {
                    HStack(spacing: 6) {
                        ForEach(unused, id: \.self) { tag in
                            Button { add(tag) } label: { Label(tag, systemImage: "plus") }
                                .buttonStyle(.bordered)
                                .controlSize(.small)
                        }
                    }
                }
                .scrollIndicators(.never)
            }
            HStack {
                Spacer()
                Button(L("Cancel"), role: .cancel) { dismiss() }
                    .keyboardShortcut(.cancelAction)
                Button(L("Done"), action: done)
                    .keyboardShortcut(.defaultAction)
            }
        }
        .padding(20)
        .frame(width: 380)
        .environment(\.locale, Localization.shared.locale)
        .onAppear { text = note.tags.joined(separator: ", ") }
    }

    private var current: [String] {
        NotesModel.cleanTags(text.split(separator: ",").map(String.init))
    }

    private func add(_ tag: String) {
        text = (current + [tag]).joined(separator: ", ")
    }

    private func done() {
        save(current)
        dismiss()
    }
}
