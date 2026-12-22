import NotesCore
import SwiftUI

/// The Trash sheet: deleted notes with their deletion date and time left, restore, delete for
/// good, and Empty Trash.
struct TrashView: View {
    @Bindable var notes: NotesModel
    @State private var confirmsEmpty = false
    @State private var pendingRemoval: TrashedNote?
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(spacing: 0) {
            Group {
                if notes.trashedNotes.isEmpty {
                    ContentUnavailableView {
                        Label(L("Trash Is Empty"), systemImage: "trash")
                    } description: {
                        Text(retentionText)
                    }
                } else {
                    List(notes.trashedNotes) { trashed in
                        TrashRow(trashed: trashed, retentionDays: notes.trashRetentionDays)
                            .contextMenu {
                                Button(L("Restore")) { notes.restore(trashed) }
                                Button(L("Delete Permanently…"), role: .destructive) { pendingRemoval = trashed }
                            }
                    }
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            Divider()
            HStack {
                Text(retentionText)
                    .font(.callout)
                    .foregroundStyle(.secondary)
                Spacer()
                Button(L("Empty Trash…"), role: .destructive) { confirmsEmpty = true }
                    .disabled(notes.trashedNotes.isEmpty)
                Button(L("Done")) { dismiss() }
                    .keyboardShortcut(.defaultAction)
            }
            .padding(12)
        }
        .frame(width: 520, height: 420)
        .environment(notes)
        .environment(\.locale, Localization.shared.locale)
        .confirmationDialog(L("Delete all notes in the Trash permanently?"), isPresented: $confirmsEmpty) {
            Button(L("Empty Trash"), role: .destructive) { notes.emptyTrash() }
        } message: {
            Text(L("You can’t undo this."))
        }
        .confirmationDialog(
            L("Delete “\(pendingRemoval?.title ?? "")” permanently?"),
            isPresented: Binding(get: { pendingRemoval != nil }, set: { if !$0 { pendingRemoval = nil } })
        ) {
            Button(L("Delete Permanently"), role: .destructive) {
                if let pendingRemoval { notes.deletePermanently(pendingRemoval) }
                pendingRemoval = nil
            }
        } message: {
            Text(L("You can’t undo this."))
        }
    }

    private var retentionText: String {
        guard let days = notes.trashRetentionDays else { return L("Notes stay in the Trash until you empty it.") }
        return L("Notes are deleted permanently \(days) days after they’re moved to the Trash.")
    }
}

private struct TrashRow: View {
    let trashed: TrashedNote
    let retentionDays: Int?
    @Environment(NotesModel.self) private var notes

    var body: some View {
        HStack {
            if trashed.isFolder || trashed.childCount > 0 {
                Image(systemName: trashed.isFolder ? "folder" : "note.text")
                    .foregroundStyle(.secondary)
                    .frame(width: 18)
            }
            VStack(alignment: .leading, spacing: 2) {
                Text(trashed.title)
                    .font(.headline)
                    .lineLimit(1)
                Text(detail)
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            }
            Spacer()
            Button(L("Restore")) { notes.restore(trashed) }
        }
        .padding(.vertical, 3)
    }

    private var detail: String {
        let deleted = trashed.deletedAt.formatted(.relative(presentation: .named).locale(Localization.shared.locale))
        let base: String
        if let retentionDays {
            // Rounded up: a note deleted just now has the full retention left.
            let left = max(0, Int((trashed.expiry(retentionDays: retentionDays).timeIntervalSinceNow / 86_400).rounded(.up)))
            base = L("Deleted \(deleted) · \(left) days left")
        } else {
            base = L("Deleted \(deleted)")
        }
        guard trashed.isFolder || trashed.childCount > 0 else { return base }
        let count = trashed.childCount == 1 ? L("1 note") : L("\(trashed.childCount) notes")
        return count + " · " + base
    }
}
