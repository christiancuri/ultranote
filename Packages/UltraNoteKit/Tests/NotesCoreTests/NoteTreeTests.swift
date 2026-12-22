import Foundation
@testable import NotesCore
import Testing

@Suite("Sidebar tree")
struct NoteTreeTests {
    private func note(_ id: String, tags: [String] = [], age: TimeInterval = 0) -> Note {
        let header = tags.isEmpty ? "" : "---\ntags: [\(tags.joined(separator: ", "))]\n---\n"
        return Note(
            id: id, url: URL(filePath: "/notes/\(id)"), markdown: header + "# \(NotePath.stem(of: NotePath.name(of: id)))",
            modified: Date(timeIntervalSince1970: 1_000_000 - age)
        )
    }

    @Test func flatWhenNothingIsOrganized() {
        let notes = [note("B.md"), note("A.md", age: 10)]
        let tree = NoteTree.build(notes: notes, folders: [])
        #expect(tree.map(\.id) == ["B.md", "A.md"])
        #expect(tree.allSatisfy { $0.children == nil })
    }

    @Test func foldersFirstByNameThenNotesAndParentNotesNest() {
        let notes = [note("Top.md"), note("Project.md", age: 5), note("Project/Child.md"), note("Work/Plan.md")]
        let tree = NoteTree.build(notes: notes, folders: ["Project", "Empty", "Work"])
        #expect(tree.map(\.id) == ["folder:Empty", "folder:Work", "Top.md", "Project.md"])
        #expect(tree[0].children == nil)
        #expect(tree[1].children?.map(\.id) == ["Work/Plan.md"])
        #expect(tree[3].children?.map(\.id) == ["Project/Child.md"])
    }

    @Test func nestedFolders() {
        let tree = NoteTree.build(notes: [note("A/B/C.md")], folders: ["A", "A/B"])
        #expect(tree.map(\.id) == ["folder:A"])
        #expect(tree[0].children?.first?.id == "folder:A/B")
        #expect(tree[0].children?.first?.children?.map(\.id) == ["A/B/C.md"])
    }

    @Test func tagsAndFilter() {
        let notes = [note("A.md", tags: ["work", "Ideas"]), note("B.md", tags: ["Work"]), note("C.md")]
        #expect(NoteTree.tags(in: notes) == ["Ideas", "work"])
        #expect(NoteTree.notes(notes, taggedWith: "WORK").map(\.id) == ["A.md", "B.md"])
    }

    @Test func remapFollowsMoves() {
        #expect(NoteTree.remap("Project.md", from: "Project", to: "Work/Project") == "Work/Project.md")
        #expect(NoteTree.remap("Project/Child.md", from: "Project.md", to: "Work/Project.md") == "Work/Project/Child.md")
        #expect(NoteTree.remap("Projects/X.md", from: "Project", to: "Other") == "Projects/X.md")
        #expect(NoteTree.remap("Work", from: "Work", to: "Jobs") == "Jobs")
        #expect(NoteTreeNode.folderPath(inID: "folder:A/B") == "A/B")
        #expect(NoteTreeNode.folderPath(inID: "A.md") == nil)
    }

    @Test func aPathFollowsTheMovesAfterIt() {
        var moves = NoteMoves()
        moves.append(from: "Old.md", to: "Plan.md")
        let since = moves.count
        moves.append(from: "Plan.md", to: "Plan.md")
        #expect(moves.count == since)
        moves.append(from: "Plan.md", to: "Trip.md")
        moves.append(from: "Trip.md", to: "Lisbon.md")
        #expect(moves.current("Plan/Hotel.md", since: since) == "Lisbon/Hotel.md")
        #expect(moves.current("Plan.md", since: since) == "Lisbon.md")
        #expect(moves.current("Old.md", since: since) == "Old.md")
        #expect(moves.current("Plan.md", since: moves.count) == "Plan.md")
    }

    @Test func theNeighbourOfAParentNoteIsNeverOneOfItsSubnotes() {
        let notes = [note("A.md"), note("P/C.md"), note("P.md"), note("P/D.md"), note("B.md")]
        #expect(NoteTree.neighbour(of: "P.md", in: notes) == "B.md")
        #expect(NoteTree.neighbour(of: "P/C.md", in: notes) == "P.md")
        #expect(NoteTree.neighbour(of: "B.md", in: notes) == "P/D.md")
        #expect(NoteTree.neighbour(of: "P.md", in: [note("P.md"), note("P/C.md")]) == nil)
        #expect(NoteTree.neighbour(of: "Gone.md", in: notes) == nil)
    }

    @Test func moveUnderANoteThroughItsChildrenFolder() async throws {
        let folder = try TemporaryFolder()
        defer { folder.remove() }
        try folder.write("# Project", to: "Project.md")
        try folder.write("# Loose", to: "Loose.md")
        let store = NoteStore(folder: folder.url)
        let children = try await store.childrenFolder(of: "Project.md")
        #expect(children == "Project")
        let moved = try await store.moveNote("Loose.md", toFolder: children)
        #expect(moved.id == "Project/Loose.md")
        let notes = try await store.list()
        let tree = NoteTree.build(notes: notes, folders: try await store.folders())
        #expect(tree.map(\.id) == ["Project.md"])
        #expect(tree[0].children?.map(\.id) == ["Project/Loose.md"])
        #expect(try await store.childrenFolder(of: "Project.md") == "Project")
    }
}
