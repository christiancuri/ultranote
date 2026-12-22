import Foundation
@testable import NotesCore
import Testing

@Suite("Trash")
struct NoteTrashTests {
    let day: TimeInterval = 86_400

    @Test func trashMovesIntoTheHiddenTrashFolder() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let note = try await store.create(markdown: "# Trash me\n\nBody")
        let now = Date(timeIntervalSince1970: 1_700_000_000)
        try await store.trash(note.id, now: now)

        #expect(try folder.names() == [".trash"])
        #expect(try await store.list().isEmpty)
        let trashed = try #require(await store.trashedNotes().first)
        #expect(trashed.fileName == "Trash me.md")
        #expect(trashed.title == "Trash me" && trashed.snippet == "Body")
        #expect(trashed.deletedAt == now)
        #expect(trashed.expiry(retentionDays: 30) == now.addingTimeInterval(30 * day))
    }

    @Test func trashingAMissingNoteFails() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        await #expect(throws: NoteStore.StoreError.noteNotFound("Nope.md")) { try await store.trash("Nope.md") }
        #expect(await store.trashedNotes().isEmpty)
    }

    @Test func sameNameTwiceKeepsBoth() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let first = try await store.create(markdown: "# Same\n\none")
        try await store.trash(first.id, now: Date(timeIntervalSince1970: 100))
        let second = try await store.create(markdown: "# Same\n\ntwo")
        try await store.trash(second.id, now: Date(timeIntervalSince1970: 200))
        #expect(await store.trashedNotes().map(\.snippet) == ["two", "one"], "most recent first")
    }

    @Test func restorePutsItBackUnderAFreeName() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let note = try await store.create(markdown: "# Plan\n\nold")
        try await store.trash(note.id)
        _ = try await store.create(markdown: "# Plan\n\nnew")
        let trashed = try #require(await store.trashedNotes().first)

        let restored = try #require(try await store.restore(trashed.id))
        #expect(restored.id == "Plan 2.md")
        #expect(try folder.read("Plan 2.md") == "# Plan\n\nold")
        #expect(await store.trashedNotes().isEmpty)
        #expect(try FileManager.default.contentsOfDirectory(atPath: folder.url.appending(path: ".trash").path(percentEncoded: false)).isEmpty)
    }

    @Test func deletePermanentlyAndEmpty() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        for name in ["A", "B", "C"] {
            try await store.trash(try await store.create(markdown: "# \(name)").id)
        }
        let first = try #require(await store.trashedNotes().first)
        try await store.deletePermanently(first.id)
        #expect(await store.trashedNotes().count == 2)
        await #expect(throws: (any Error).self) { try await store.deletePermanently("..") }
        try await store.emptyTrash()
        #expect(await store.trashedNotes().isEmpty)
        #expect(try folder.names() == [".trash"], "the notes folder itself is untouched")
    }

    @Test func purgeRemovesOnlyExpiredEntries() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let now = Date(timeIntervalSince1970: 1_700_000_000)
        try await store.trash(try await store.create(markdown: "# Old").id, now: now.addingTimeInterval(-31 * day))
        try await store.trash(try await store.create(markdown: "# Edge").id, now: now.addingTimeInterval(-30 * day))
        try await store.trash(try await store.create(markdown: "# Fresh").id, now: now.addingTimeInterval(-29 * day))
        #expect(await store.purgeTrash(olderThan: 30, now: now) == 2)
        #expect(await store.trashedNotes().map(\.title) == ["Fresh"])
    }

    @Test func foreignEntriesAreSkipped() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        try FileManager.default.createDirectory(at: folder.url.appending(path: ".trash/junk"), withIntermediateDirectories: true)
        try folder.write("x", to: ".trash/junk/readme.txt")
        try FileManager.default.createDirectory(at: folder.url.appending(path: ".trash/manual"), withIntermediateDirectories: true)
        try folder.write("# Manual", to: ".trash/manual/Manual.md")
        let store = NoteStore(folder: folder.url)
        let trashed = await store.trashedNotes()
        #expect(trashed.map(\.title) == ["Manual"], "no timestamp: falls back to the folder's date")
    }
}
