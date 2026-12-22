import NotesCore
import SwiftUI

/// Search field and the notes: a tree of folders, parent notes and notes (folders first by
/// name, then notes most recently modified first), or a flat list while searching or
/// filtering by tag. With no folders and no tags it is the plain list of notes.
struct SidebarView: View {
    @Bindable var notes: NotesModel

    var body: some View {
        let visible = notes.visibleNotes
        let tags = notes.allTags
        List(selection: selection) {
            if notes.isFiltering {
                Section {
                    ForEach(visible) { note in
                        NoteRow(note: note, showsFolder: true)
                            .tag(note.id)
                            .draggable(note.id)
                    }
                } header: {
                    if let tag = notes.tagFilter {
                        TagFilterHeader(tag: tag) { notes.tagFilter = nil }
                    }
                }
            } else {
                SidebarTreeRows(nodes: notes.tree, notes: notes)
            }
            if !tags.isEmpty {
                Section(L("Tags")) {
                    ForEach(tags, id: \.self) { tag in
                        TagFilterRow(tag: tag, isActive: notes.tagFilter?.caseInsensitiveCompare(tag) == .orderedSame) {
                            notes.toggleTagFilter(tag)
                        }
                    }
                }
            }
        }
        .contextMenu(forSelectionType: String.self) { ids in
            SidebarMenu(notes: notes, id: ids.count == 1 ? ids.first : nil)
        }
        .dropDestination(for: String.self) { items, _ in
            guard let item = items.first else { return false }
            return notes.drop(item, onto: nil)
        }
        .searchable(text: $notes.query, placement: .sidebar, prompt: Text(L("Search")))
        .onDeleteCommand { deleteSelection() }
        .overlay { emptyState(visible) }
        .safeAreaInset(edge: .bottom, spacing: 0) {
            Button { notes.showTrash() } label: {
                Label(notes.trashedNotes.isEmpty ? L("Trash") : L("Trash (\(notes.trashedNotes.count))"), systemImage: "trash")
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .contentShape(.rect)
            }
            .buttonStyle(.plain)
            .foregroundStyle(.secondary)
            .padding(.horizontal, 12)
            .padding(.vertical, 8)
            .help(L("Show the notes you deleted"))
        }
        .sheet(isPresented: $notes.isTrashVisible) { TrashView(notes: notes) }
        .toolbar {
            ToolbarItem {
                Button(L("New Note"), systemImage: "square.and.pencil") { notes.newNote() }
                    .help(L("New Note (⌘N)"))
            }
        }
    }

    /// A selected folder row shows as selected; selecting it opens no note.
    private var selection: Binding<String?> {
        Binding(
            get: { notes.selectedFolder.map(NoteTreeNode.folderID) ?? notes.selectedID },
            set: { notes.select($0) }
        )
    }

    private func deleteSelection() {
        if let folder = notes.selectedFolder {
            notes.requestFolderDeletion(folder)
        } else {
            notes.requestDeletion()
        }
    }

    @ViewBuilder
    private func emptyState(_ visible: [Note]) -> some View {
        if notes.isLoaded, visible.isEmpty, notes.isFiltering || notes.folders.isEmpty {
            if !notes.isFiltering {
                ContentUnavailableView {
                    Label(L("No Notes"), systemImage: "note.text")
                } description: {
                    Text(L("Press ⌘N to write your first note."))
                }
            } else if notes.query.isEmpty {
                ContentUnavailableView(L("No Notes"), systemImage: "tag")
            } else {
                ContentUnavailableView {
                    Label(L("No Results for “\(notes.query)”"), systemImage: "magnifyingglass")
                } description: {
                    Text(L("Check the spelling or try a new search."))
                }
            }
        }
    }
}

/// One level of the tree; rows with children are disclosure groups whose state lives in
/// ``NotesModel/expanded``.
struct SidebarTreeRows: View {
    let nodes: [NoteTreeNode]
    @Bindable var notes: NotesModel

    var body: some View {
        ForEach(nodes) { node in
            if let children = node.children {
                DisclosureGroup(isExpanded: expansion(of: node.id)) {
                    SidebarTreeRows(nodes: children, notes: notes)
                } label: {
                    row(node)
                }
            } else {
                row(node)
            }
        }
    }

    private func row(_ node: NoteTreeNode) -> some View {
        Group {
            switch node.kind {
            case .folder(let path):
                Label(NotePath.name(of: path), systemImage: "folder")
            case .note(let note):
                NoteRow(note: note)
            }
        }
        .tag(node.id)
        .draggable(node.id)
        .dropDestination(for: String.self) { items, _ in
            guard let item = items.first else { return false }
            return notes.drop(item, onto: node.id)
        }
    }

    private func expansion(of id: String) -> Binding<Bool> {
        Binding(
            get: { notes.expanded.contains(id) },
            set: { if $0 { notes.expanded.insert(id) } else { notes.expanded.remove(id) } }
        )
    }
}

struct NoteRow: View {
    let note: Note
    /// Shows the folder (in the flat search and tag lists).
    var showsFolder = false

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(note.title)
                .font(.headline)
                .lineLimit(1)
            HStack(alignment: .firstTextBaseline, spacing: 6) {
                Text(note.modified, format: .relative(presentation: .named).locale(Localization.shared.locale))
                    .foregroundStyle(.secondary)
                    .fixedSize()
                Text(note.snippet.isEmpty ? L("No additional text") : note.snippet)
                    .foregroundStyle(.tertiary)
                    .lineLimit(1)
            }
            .font(.subheadline)
            if showsFolder, !note.folder.isEmpty {
                Label(note.folder.replacingOccurrences(of: "/", with: " › "), systemImage: "folder")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            }
            if !note.tags.isEmpty {
                TagChips(tags: note.tags)
            }
        }
        .padding(.vertical, 3)
    }
}

/// A note's tags as small capsules.
struct TagChips: View {
    let tags: [String]

    var body: some View {
        HStack(spacing: 4) {
            ForEach(tags, id: \.self) { tag in
                Text(tag)
                    .font(.caption2)
                    .padding(.horizontal, 6)
                    .padding(.vertical, 1)
                    .background(.quaternary, in: .capsule)
                    .lineLimit(1)
            }
        }
        .foregroundStyle(.secondary)
    }
}

private struct TagFilterRow: View {
    let tag: String
    let isActive: Bool
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            HStack {
                Label(tag, systemImage: "tag")
                Spacer()
                if isActive { Image(systemName: "checkmark").foregroundStyle(.tint) }
            }
            .contentShape(.rect)
        }
        .buttonStyle(.plain)
        .help(isActive ? L("Show all notes") : L("Show only notes tagged “\(tag)”"))
    }
}

private struct TagFilterHeader: View {
    let tag: String
    let clear: () -> Void

    var body: some View {
        HStack {
            Label(tag, systemImage: "tag")
            Spacer()
            Button(L("Show All"), action: clear)
                .buttonStyle(.link)
        }
    }
}
