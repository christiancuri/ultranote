import Foundation
@testable import NotesCore
import Testing

@Suite("Trash with folders")
struct NoteTrashFolderTests {
    private func exists(_ folder: TemporaryFolder, _ path: String) -> Bool {
        FileManager.default.fileExists(atPath: folder.url.appending(path: path).path(percentEncoded: false))
    }

    @Test func noteInAFolderRestoresToItsFolder() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let work = try await store.createFolder(named: "Work")
        let inner = try await store.createFolder(named: "Inner", in: work)
        let note = try await store.createNote(markdown: "# Deep\n\nx", inFolder: inner)
        try await store.trash(note.id)

        let trashed = try #require(await store.trashedNotes().first)
        #expect(trashed.originalFolder == "Work/Inner" && !trashed.isFolder && trashed.childCount == 0)
        // The folder is gone meanwhile: restore recreates it.
        try FileManager.default.removeItem(at: folder.url.appending(path: "Work"))
        let restored = try #require(try await store.restore(trashed.id))
        #expect(restored.id == "Work/Inner/Deep.md")
        #expect(await store.trashedNotes().isEmpty)
    }

    @Test func restoreFallsBackToTheTopLevel() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let work = try await store.createFolder(named: "Work")
        let note = try await store.createNote(markdown: "# N", inFolder: work)
        try await store.trash(note.id)
        // A file now sits where the folder was: it cannot be recreated.
        try FileManager.default.removeItem(at: folder.url.appending(path: "Work"))
        try folder.write("blocker", to: "Work")
        let trashed = try #require(await store.trashedNotes().first)
        #expect(try await store.restore(trashed.id)?.id == "N.md")
    }

    @Test func parentNoteTrashesWithItsChildren() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let parent = try await store.create(markdown: "# Project\n\nabout")
        let child = try await store.createChild(of: parent.id)
        _ = try await store.createChild(of: parent.id)
        _ = try await store.open(child.id)
        try await store.trash(parent.id)

        #expect(try folder.names() == [".trash"])
        let trashed = try #require(await store.trashedNotes().first)
        #expect(trashed.title == "Project" && !trashed.isFolder && trashed.childCount == 2)
        #expect(await store.diskState(of: child.id) == .missing)

        let restored = try #require(try await store.restore(trashed.id))
        #expect(restored.id == "Project.md" && restored.isParent)
        #expect(exists(folder, "Project/Untitled.md") && exists(folder, "Project/Untitled 2.md"))
    }

    @Test func folderTrashesAsOneEntry() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let work = try await store.createFolder(named: "Work")
        let inner = try await store.createFolder(named: "Inner", in: work)
        _ = try await store.createNote(markdown: "# A", inFolder: inner)
        _ = try await store.createNote(markdown: "# B", inFolder: inner)
        let now = Date(timeIntervalSince1970: 1_700_000_000)
        try await store.trashFolder(inner, now: now)

        #expect(try await store.folders() == ["Work"])
        let trashed = try #require(await store.trashedNotes().first)
        #expect(trashed.isFolder && trashed.title == "Inner" && trashed.childCount == 2)
        #expect(trashed.originalFolder == "Work" && trashed.deletedAt == now)

        // A new folder took the name meanwhile: the restored one gets a suffix.
        _ = try await store.createFolder(named: "Inner", in: work)
        #expect(try await store.restore(trashed.id) == nil)
        #expect(try await store.folders() == ["Work", "Work/Inner", "Work/Inner 2"])
        #expect(exists(folder, "Work/Inner 2/A.md"))
    }

    @Test func trashingAParentFolderTakesItsNote() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let parent = try await store.create(markdown: "# Project")
        _ = try await store.createChild(of: parent.id)
        try await store.trashFolder("Project")
        #expect(try folder.names() == [".trash"])
        let trashed = try #require(await store.trashedNotes().first)
        #expect(trashed.fileName == "Project.md" && trashed.childCount == 1)
        await #expect(throws: (any Error).self) { try await store.trashFolder("") }
    }
}
