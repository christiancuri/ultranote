import Foundation
@testable import NotesCore
import Testing

@Suite("Folders, parent notes and tags")
struct NoteFolderTests {
    private func makeDirectory(_ folder: TemporaryFolder, _ path: String) throws {
        try FileManager.default.createDirectory(at: folder.url.appending(path: path), withIntermediateDirectories: true)
    }

    private func exists(_ folder: TemporaryFolder, _ path: String) -> Bool {
        FileManager.default.fileExists(atPath: folder.url.appending(path: path).path(percentEncoded: false))
    }

    @Test func listIsRecursiveAndSkipsHiddenAndAttachments() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        try makeDirectory(folder, "Work/2026/attachments")
        try makeDirectory(folder, ".ultranote")
        try makeDirectory(folder, "Empty")
        try folder.write("# Root", to: "Root.md")
        try folder.write("# Plan", to: "Work/Plan.md")
        try folder.write("# Deep", to: "Work/2026/Deep.md")
        try folder.write("# Img", to: "Work/2026/attachments/x.md")
        try folder.write("# Hidden", to: ".ultranote/h.md")
        try folder.write("# Dot", to: "Work/.dot.md")
        let store = NoteStore(folder: folder.url)

        let notes = try await store.list()
        #expect(Set(notes.map(\.id)) == ["Root.md", "Work/Plan.md", "Work/2026/Deep.md"])
        let deep = try #require(notes.first { $0.title == "Deep" })
        #expect(deep.folder == "Work/2026" && deep.fileName == "Deep.md")
        #expect(try await store.folders() == ["Empty", "Work", "Work/2026"])
    }

    @Test func openStripsFrontMatterAndSaveKeepsIt() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        try makeDirectory(folder, "Work")
        let file = "---\ntags: [a, b]\nauthor: me\n---\n# Plan\n\nv1"
        try folder.write(file, to: "Work/Plan.md")
        let store = NoteStore(folder: folder.url)

        let note = try await store.open("Work/Plan.md")
        #expect(note.body == "# Plan\n\nv1" && note.markdown == file)
        #expect(note.tags == ["a", "b"] && note.title == "Plan" && note.snippet == "v1")
        guard case .saved(let saved) = try await store.save(note.id, markdown: "# Plan\n\nv2") else {
            Issue.record("expected a plain save")
            return
        }
        #expect(saved.id == "Work/Plan.md")
        #expect(try folder.read("Work/Plan.md") == "---\ntags: [a, b]\nauthor: me\n---\n# Plan\n\nv2")
        // Saving the unchanged body is byte-exact.
        _ = try await store.save(note.id, markdown: "# Plan\n\nv2")
        #expect(try folder.read("Work/Plan.md") == "---\ntags: [a, b]\nauthor: me\n---\n# Plan\n\nv2")
    }

    @Test func conflictDetectionStillComparesWholeFiles() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        try folder.write("---\ntags: [a]\n---\n# N\nv1", to: "N.md")
        let store = NoteStore(folder: folder.url)
        _ = try await store.open("N.md")
        // An external change to the front matter only is still a change.
        try folder.write("---\ntags: [b]\n---\n# N\nv1", to: "N.md")
        guard case .conflict(_, let copy) = try await store.save("N.md", markdown: "# N\nmine") else {
            Issue.record("expected a conflict")
            return
        }
        #expect(copy.id == "N (conflict).md")
        #expect(try folder.read("N (conflict).md") == "---\ntags: [a]\n---\n# N\nmine")
        #expect(try folder.read("N.md") == "---\ntags: [b]\n---\n# N\nv1")
    }

    @Test func setTagsRewritesOnlyTheFrontMatter() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let note = try await store.create(markdown: "# Hello\n\nBody")
        _ = try await store.open(note.id)
        let tagged = try await store.setTags(["work", "#Ideas"], for: note.id)
        #expect(tagged.tags == ["work", "Ideas"] && tagged.body == "# Hello\n\nBody")
        #expect(try folder.read("Hello.md") == "---\ntags: [work, Ideas]\n---\n# Hello\n\nBody")
        #expect(await store.diskState(of: note.id) == .unchanged, "the conflict base follows")
        // A following save of the body keeps the tags.
        _ = try await store.save(note.id, markdown: "# Hello\n\nMore")
        #expect(try folder.read("Hello.md") == "---\ntags: [work, Ideas]\n---\n# Hello\n\nMore")
        _ = try await store.setTags([], for: note.id)
        #expect(try folder.read("Hello.md") == "# Hello\n\nMore")
    }

    @Test func saveRenameKeepsTheFolder() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let work = try await store.createFolder(named: "Work")
        let note = try await store.createNote(markdown: "# Draft", inFolder: work)
        #expect(note.id == "Work/Draft.md" && note.folder == "Work")
        guard case .saved(let renamed) = try await store.save(note.id, markdown: "# Final") else {
            Issue.record("expected a plain save")
            return
        }
        #expect(renamed.id == "Work/Final.md")
        #expect(exists(folder, "Work/Final.md") && !exists(folder, "Work/Draft.md"))
    }

    @Test func createFolderIsUniqueAndNeverPairsWithANote() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        try folder.write("# Ideas", to: "Ideas.md")
        let store = NoteStore(folder: folder.url)
        #expect(try await store.createFolder(named: "Ideas") == "Ideas 2", "Ideas/ would make Ideas.md a parent")
        #expect(try await store.createFolder(named: "a/b") == "a-b")
        #expect(try await store.createFolder(named: "Sub", in: "a-b") == "a-b/Sub")
        await #expect(throws: NoteStore.StoreError.folderNotFound("Nope")) { try await store.createFolder(named: "X", in: "Nope") }
        await #expect(throws: NoteStore.StoreError.invalidPath("../out")) { try await store.createFolder(named: "X", in: "../out") }
        await #expect(throws: (any Error).self) { try await store.createNote(inFolder: ".trash") }
        await #expect(throws: (any Error).self) { try await store.open("../escape.md") }
    }

    @Test func newNoteAvoidsAnUnrelatedFolderName() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        try makeDirectory(folder, "Trip")
        let store = NoteStore(folder: folder.url)
        let note = try await store.create(markdown: "# Trip")
        #expect(note.id == "Trip 2.md" && !note.isParent)
    }

    @Test func createChildMakesAParent() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let parent = try await store.create(markdown: "# Project")
        #expect(!parent.isParent)
        let child = try await store.createChild(of: parent.id)
        #expect(child.id == "Project/Untitled.md" && child.folder == "Project")
        let second = try await store.createChild(of: parent.id)
        #expect(second.id == "Project/Untitled 2.md")
        let reread = try await store.open(parent.id)
        #expect(reread.isParent && reread.childrenFolder == "Project")
        #expect(await store.parentNoteID(ofFolder: "Project") == "Project.md")
        #expect(await store.parentNoteID(ofFolder: "Other") == nil)
    }

    @Test func renamingAParentRenamesItsFolder() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let parent = try await store.create(markdown: "# Project")
        let child = try await store.createChild(of: parent.id)
        _ = try await store.open(child.id)
        guard case .saved(let renamed) = try await store.save(parent.id, markdown: "# Launch") else {
            Issue.record("expected a plain save")
            return
        }
        #expect(renamed.id == "Launch.md" && renamed.isParent)
        #expect(try folder.names() == ["Launch.md", "Launch"])
        #expect(exists(folder, "Launch/Untitled.md"))
        // The open child follows the move: its conflict base moved with it.
        #expect(await store.diskState(of: "Launch/Untitled.md") == .unchanged)
    }

    @Test func parentRenameAvoidsATakenFolderName() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        try makeDirectory(folder, "Launch")
        let store = NoteStore(folder: folder.url)
        let parent = try await store.create(markdown: "# Project")
        _ = try await store.createChild(of: parent.id)
        let renamed = try await store.rename(parent.id, to: "Launch")
        #expect(renamed.id == "Launch 2.md" && renamed.isParent)
        #expect(exists(folder, "Launch 2/Untitled.md"))
    }

    @Test func moveNoteAndParent() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let archive = try await store.createFolder(named: "Archive")
        let plain = try await store.create(markdown: "# Plain")
        let moved = try await store.moveNote(plain.id, toFolder: archive)
        #expect(moved.id == "Archive/Plain.md")
        let back = try await store.moveNote(moved.id, toFolder: "")
        #expect(back.id == "Plain.md")

        let parent = try await store.create(markdown: "# Project")
        _ = try await store.createChild(of: parent.id)
        let movedParent = try await store.moveNote(parent.id, toFolder: archive)
        #expect(movedParent.id == "Archive/Project.md" && movedParent.isParent)
        #expect(exists(folder, "Archive/Project/Untitled.md") && !exists(folder, "Project"))
        await #expect(throws: NoteStore.StoreError.invalidMove("Archive/Project.md")) {
            try await store.moveNote("Archive/Project.md", toFolder: "Archive/Project")
        }

        // A name collision in the destination gets a suffix.
        _ = try await store.create(markdown: "# Plain")
        let clash = try await store.moveNote("Plain.md", toFolder: archive)
        let other = try await store.create(markdown: "# Plain")
        let suffixed = try await store.moveNote(other.id, toFolder: archive)
        #expect(clash.id == "Archive/Plain.md" && suffixed.id == "Archive/Plain 2.md")
    }

    @Test func renameAndMoveFolders() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let work = try await store.createFolder(named: "Work")
        let inner = try await store.createFolder(named: "Inner", in: work)
        let note = try await store.createNote(markdown: "# Deep", inFolder: inner)
        _ = try await store.open(note.id)

        let renamed = try await store.renameFolder(work, to: "Job")
        #expect(renamed == "Job")
        #expect(try await store.list().map(\.id) == ["Job/Inner/Deep.md"])
        #expect(await store.diskState(of: "Job/Inner/Deep.md") == .unchanged)

        await #expect(throws: NoteStore.StoreError.invalidMove("Job")) { try await store.moveFolder("Job", into: "Job/Inner") }
        await #expect(throws: NoteStore.StoreError.invalidMove("Job")) { try await store.moveFolder("Job", into: "Job") }
        let movedInner = try await store.moveFolder("Job/Inner", into: "")
        #expect(movedInner == "Inner")
        #expect(try await store.folders() == ["Inner", "Job"])
        let movedBack = try await store.moveFolder("Inner", into: "Job")
        #expect(movedBack == "Job/Inner")
    }

    @Test func renamingAParentFolderRenamesItsNote() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        let store = NoteStore(folder: folder.url)
        let parent = try await store.create(markdown: "# Project")
        _ = try await store.createChild(of: parent.id)
        let destination = try await store.createFolder(named: "Dest")
        #expect(try await store.renameFolder("Project", to: "Renamed") == "Renamed")
        #expect(exists(folder, "Renamed.md") && exists(folder, "Renamed/Untitled.md"))
        #expect(try await store.moveFolder("Renamed", into: destination) == "Dest/Renamed")
        #expect(exists(folder, "Dest/Renamed.md") && exists(folder, "Dest/Renamed/Untitled.md"))
    }
}

struct NoteSearchTagTests {
    private let notes = [
        Note(url: URL(filePath: "/n/A.md"), markdown: "---\ntags: [work, Ação]\n---\n# Alpha\n\nnothing", modified: .now),
        Note(url: URL(filePath: "/n/B.md"), markdown: "# Beta\n\nwork in progress", modified: .now),
    ]

    @Test func plainTermsMatchTagsToo() {
        #expect(NoteSearch.filter(notes, query: "acao").map(\.title) == ["Alpha"])
        #expect(Set(NoteSearch.filter(notes, query: "work").map(\.title)) == ["Alpha", "Beta"])
    }

    @Test func hashTermsMatchTagsOnly() {
        #expect(NoteSearch.filter(notes, query: "#work").map(\.title) == ["Alpha"])
        #expect(NoteSearch.filter(notes, query: "#progress").isEmpty)
        #expect(NoteSearch.filter(notes, query: "#WORK alpha").map(\.title) == ["Alpha"])
    }

    @Test func frontMatterIsNotSearchedAsText() {
        #expect(NoteSearch.filter(notes, query: "tags").isEmpty)
    }
}
