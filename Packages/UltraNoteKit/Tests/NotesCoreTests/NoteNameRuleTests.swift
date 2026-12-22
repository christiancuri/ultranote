import Foundation
@testable import NotesCore
import Testing

@Suite("File names and bytes that must survive")
struct NoteNameRuleTests {
    private func saved(_ store: NoteStore, _ id: String, _ body: String) async throws -> Note {
        guard case .saved(let note) = try await store.save(id, markdown: body) else { throw CocoaError(.fileWriteUnknown) }
        return note
    }

    @Test func aNameFromTheOldRuleStaysUntilTheTitleChanges() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        try folder.write("# What?\n\nv1", to: "What?.md")
        let store = NoteStore(folder: folder.url)

        let note = try await store.open("What?.md")
        #expect(try await saved(store, note.id, "# What?\n\nv2").id == "What?.md")
        #expect(try await store.setTags(["a"], for: note.id).id == "What?.md")
        #expect(try await store.createChild(of: note.id).id == "What?/Untitled.md")
        #expect(try await store.renameFolder("What?", to: "What?") == "What?")
        #expect(try folder.names() == ["What?.md", "What?"])
        #expect(try await saved(store, note.id, "# What? Now\n\nv2").id == "What- Now.md")
        #expect(try folder.names() == ["What- Now.md", "What- Now"])
    }

    @Test func aFileNamedByHandStaysUntilTheTitleChanges() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        try folder.write("# Meeting notes\n\nv1", to: "2026-01-05.md")
        let store = NoteStore(folder: folder.url)
        // Saved without opening first, too.
        #expect(try await saved(store, "2026-01-05.md", "# Meeting notes\n\nv2").id == "2026-01-05.md")
        #expect(try await saved(store, "2026-01-05.md", "# Meeting\n\nv2").id == "Meeting.md")
    }

    @Test func aFailedRenameIsRetriedOnTheNextSave() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let work = try await store.createFolder(named: "Work")
        let note = try await store.createNote(markdown: "# Old", inFolder: work)
        let path = folder.url.appending(path: note.id).path(percentEncoded: false)
        // An immutable file cannot be renamed; its new content is already on disk.
        try folder.write("# New", to: note.id)
        try FileManager.default.setAttributes([.immutable: true], ofItemAtPath: path)
        await #expect(throws: (any Error).self) { try await store.save(note.id, markdown: "# New") }
        try FileManager.default.setAttributes([.immutable: false], ofItemAtPath: path)
        #expect(try await saved(store, note.id, "# New").id == "Work/New.md")
    }

    @Test func aConflictCopyFollowsTheNewRule() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        try folder.write("# What?\nv1", to: "What?.md")
        let store = NoteStore(folder: folder.url)
        _ = try await store.open("What?.md")
        try folder.write("# What?\nexternal", to: "What?.md")
        guard case .conflict(let original, let copy) = try await store.save("What?.md", markdown: "# What?\nmine") else {
            Issue.record("expected a conflict")
            return
        }
        #expect(original.id == "What?.md" && copy.id == "What- (conflict).md")
    }

    @Test func foldersFollowTheRule() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        #expect(try await store.createFolder(named: "Q&A: why?.") == "Q&A- why-")
        #expect(try await store.createFolder(named: "aux") == "aux-")
        #expect(try await store.renameFolder("aux-", to: "Done...") == "Done")
    }

    @Test(arguments: [
        Data("---\r\ntags: [a]\r\n---\r\n# Title\r\n\r\nText\r\n".utf8),
        Data([0xEF, 0xBB, 0xBF]) + Data("# Title\n\nText\n".utf8),
        Data("# Title\n\ncaf".utf8) + Data([0xE9]),
    ])
    func anUnchangedBodyKeepsTheOriginalBytes(bytes: Data) async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let file = folder.url.appending(path: "Title.md")
        try bytes.write(to: file)
        let store = NoteStore(folder: folder.url)
        let note = try await store.open("Title.md")
        #expect(note.title == "Title")
        _ = try await store.save(note.id, markdown: note.body)
        _ = try await store.save(note.id, markdown: note.body.replacingOccurrences(of: "\r\n", with: "\n"))
        #expect(try Data(contentsOf: file) == bytes)
    }

    @Test func anEditKeepsUTF16AndTheHeader() async throws {
        func utf16(_ text: String) -> Data { Data([0xFF, 0xFE]) + (text.data(using: .utf16LittleEndian) ?? Data()) }
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let file = folder.url.appending(path: "T.md")
        try utf16("---\r\ntags: [a]\r\n---\r\n# T\r\nv1 é").write(to: file)
        let store = NoteStore(folder: folder.url)
        let note = try await store.open("T.md")
        #expect(note.tags == ["a"] && note.title == "T")
        _ = try await store.save(note.id, markdown: "# T\nv2 😀")
        #expect(try Data(contentsOf: file) == utf16("---\r\ntags: [a]\r\n---\r\n# T\nv2 😀"))
        _ = try await store.setTags(["b"], for: note.id)
        #expect(try Data(contentsOf: file) == utf16("---\r\ntags: [b]\r\n---\r\n# T\nv2 😀"))
    }

    /// The next save must go to the renamed file, with its tags, not to a second one.
    @Test func aRenameWhoseFileCannotBeReadBackIsARename() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        try folder.write("---\ntags: [a]\n---\n# Old\n", to: "Old.md")
        let store = NoteStore(folder: folder.url)
        _ = try await store.open("Old.md")
        try FileManager.default.setAttributes([.posixPermissions: 0], ofItemAtPath: folder.url.appending(path: "Old.md").path(percentEncoded: false))
        let renamed = try await store.rename("Old.md", to: "New")
        #expect(renamed.id == "New.md" && renamed.tags == ["a"] && renamed.body == "# Old\n")
        try FileManager.default.setAttributes([.posixPermissions: 0o644], ofItemAtPath: folder.url.appending(path: "New.md").path(percentEncoded: false))
        guard case .saved(let saved) = try await store.save(renamed.id, markdown: "# New\n\nText\n") else {
            Issue.record("expected a save")
            return
        }
        #expect(saved.id == "New.md")
        #expect(try folder.names() == ["New.md"])
        #expect(try folder.read("New.md") == "---\ntags: [a]\n---\n# New\n\nText\n")
    }

    @Test func anEditKeepsTheMarkAndTheHeader() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let file = folder.url.appending(path: "T.md")
        let mark = Data([0xEF, 0xBB, 0xBF])
        try (mark + Data("---\r\ntags: [a]\r\n---\r\n# T\r\nv1".utf8)).write(to: file)
        let store = NoteStore(folder: folder.url)
        let note = try await store.open("T.md")
        #expect(note.tags == ["a"] && note.body == "# T\r\nv1")
        _ = try await store.save(note.id, markdown: "# T\nv2")
        #expect(try Data(contentsOf: file) == mark + Data("---\r\ntags: [a]\r\n---\r\n# T\nv2".utf8))
        _ = try await store.setTags(["b"], for: note.id)
        #expect(try Data(contentsOf: file) == mark + Data("---\r\ntags: [b]\r\n---\r\n# T\nv2".utf8))
    }
}
